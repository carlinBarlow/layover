using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>
/// A titled row of Browse cards. Carries the page's commands, since its cards can't reach the page.
/// Recommendation rows also carry Not interested (<see cref="HideCommand"/>), which takes cards out of them.
/// </summary>
public sealed record BrowseRowViewModel(string Title, ObservableCollection<BrowseItemViewModel> Items,
                                        IRelayCommand<BrowseItemViewModel> OpenCommand, IRelayCommand<BrowseItemViewModel>? HideCommand = null)
{
    public bool IsRecommendation => HideCommand is not null;
}

/// <summary>
/// The Browse page: TMDB lists and search, and what Radarr and Sonarr are downloading. Only movie rows show when
/// just Radarr is set up, and only show rows with just Sonarr.
/// </summary>
public partial class BrowseViewModel : ObservableObject, INavigationAware
{
    private static readonly TimeSpan QueueInterval = TimeSpan.FromSeconds(5);

    private readonly IBrowseService _browse;
    private readonly IDownloadService _downloads;
    private readonly IRecommendationService _recommendations;
    private readonly ILibraryReader _reader;
    private readonly INavigationService _navigation;
    private readonly ILogger<BrowseViewModel> _log;
    private readonly DispatcherTimer _queueTimer = new() { Interval = QueueInterval };
    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly SemaphoreSlim _posterSlots = new(6, 6);
    private LibraryTmdbIds _library = new(new HashSet<int>(), new HashSet<int>());
    private IReadOnlyList<QueueItem> _queueItems = [];
    private CancellationTokenSource? _searchCts;
    private bool _loaded;

    // What the recommendation rows were made from, to remake them when Settings changes something
    private int _recommendationsVersion = -1;
    private bool _loadingRecommendations;

    public BrowseViewModel(IBrowseService browse, IDownloadService downloads, IRecommendationService recommendations,
                           ILibraryReader reader, INavigationService navigation, ILogger<BrowseViewModel> log)
    {
        _browse = browse;
        _downloads = downloads;
        _recommendations = recommendations;
        _reader = reader;
        _navigation = navigation;
        _log = log;
        _queueTimer.Tick += async (_, _) => await RefreshQueueAsync();
        _searchDelay.Tick += async (_, _) => { _searchDelay.Stop(); await SearchAsync(); };

        // Poll only while this page is on screen; it stays alive in the back history while a detail page is open
        WeakEventManager<INavigationService, EventArgs>.AddHandler(navigation, nameof(INavigationService.Navigated), OnNavigated);
    }

    public ObservableCollection<BrowseRowViewModel> Rows { get; } = [];
    public ObservableCollection<QueueItemViewModel> Queue { get; } = [];

    [ObservableProperty]
    private bool _hasQueue;

    /// <summary>Radarr or Sonarr couldn't be asked for the queue ("Radarr isn't running…").</summary>
    [ObservableProperty]
    private string? _queueMessage;

    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Why nothing can be shown (no TMDB key, offline). Null when all is well.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _errorMessage;

    public bool HasError => ErrorMessage is not null;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRows))]
    private bool _isSearchMode;

    [ObservableProperty]
    private IReadOnlyList<BrowseItemViewModel> _searchResults = [];

    [ObservableProperty]
    private string? _searchStatus;

    public bool ShowRows => !IsSearchMode && !HasError;

    private bool Movies => _downloads.IsConfigured(ArrApp.Radarr);
    private bool Shows => _downloads.IsConfigured(ArrApp.Sonarr);

    public string SearchPlaceholder => (Movies, Shows) switch
    {
        (true, false) => "Search movies",
        (false, true) => "Search shows",
        _ => "Search movies and shows",
    };

    public async Task OnNavigatedToAsync(object? parameter)
    {
        _queueTimer.Start();
        await Task.WhenAll(LoadRowsAsync(), RefreshQueueAsync());
    }

    private void OnNavigated(object? sender, EventArgs e)
    {
        if (_navigation.Current == this)
        {
            _queueTimer.Start();
            _ = RefreshBadgesAsync();   // something may have been requested or added on a detail page
            _ = RefreshQueueAsync();
            if (_loaded && _recommendations.Version != _recommendationsVersion) _ = ReloadRecommendationsAsync();
        }
        else _queueTimer.Stop();
    }

    [RelayCommand]
    private async Task Retry()
    {
        _loaded = false;
        await LoadRowsAsync();
        if (IsSearchMode) await SearchAsync();
    }

    private async Task LoadRowsAsync()
    {
        if (_loaded) return;
        if (!_browse.IsAvailable)
        {
            ErrorMessage = "Browse uses TMDB to find titles. Add a TMDB API key in Settings, under Metadata.";
            return;
        }

        IsLoading = true;
        ErrorMessage = null;

        // Recommendations take a call per seed the first time, so they run alongside the lists and slot in above them
        _recommendationsVersion = _recommendations.Version;
        var recommendations = FetchRecommendationsAsync();
        try
        {
            _library = await _reader.GetTmdbIdsAsync();
            var lists = new List<(string Title, BrowseList List)> { ("Trending this week", BrowseList.Trending) };
            if (Movies) lists.Add(("Popular movies", BrowseList.PopularMovies));
            if (Shows) lists.Add(("Popular shows", BrowseList.PopularShows));
            if (Movies) lists.Add(("Top rated movies", BrowseList.TopRatedMovies));
            if (Shows) lists.Add(("Top rated shows", BrowseList.TopRatedShows));

            var results = await Task.WhenAll(lists.Select(l => _browse.GetListAsync(l.List)));
            Rows.Clear();
            for (var i = 0; i < lists.Count; i++)
            {
                var items = ToCards(results[i]);
                if (items.Count > 0) Rows.Add(new BrowseRowViewModel(lists[i].Title, new(items), OpenCommand));
            }
            _loaded = true;
            UpdateBadges();
            LoadPosters(Rows.SelectMany(r => r.Items));
        }
        catch (Exception ex)
        {
            _log.LogInformation("Browse lists failed: {Reason}", ex.Message);
            ErrorMessage = "Couldn't reach TMDB. Check your internet connection and try again.";
        }
        finally { IsLoading = false; }

        var set = await recommendations;
        if (_loaded) ShowRecommendations(set);
    }

    // ------------------------------------------------------------------ recommendations

    /// <summary>Never throws: recommendations are extra, so a failure just means no rows.</summary>
    private async Task<RecommendationSet> FetchRecommendationsAsync()
    {
        try { return await _recommendations.GetAsync(Movies, Shows); }
        catch (Exception ex)
        {
            _log.LogInformation("Recommendations failed: {Reason}", ex.Message);
            return RecommendationSet.Empty;
        }
    }

    /// <summary>Settings turned them on or off, or brought hidden titles back.</summary>
    private async Task ReloadRecommendationsAsync()
    {
        if (_loadingRecommendations) return;
        _loadingRecommendations = true;
        try
        {
            _recommendationsVersion = _recommendations.Version;
            var set = await FetchRecommendationsAsync();
            ShowRecommendations(set);
        }
        finally { _loadingRecommendations = false; }
    }

    /// <summary>Replaces the recommendation rows at the top of the page.</summary>
    private void ShowRecommendations(RecommendationSet set)
    {
        foreach (var old in Rows.Where(r => r.IsRecommendation).ToList()) Rows.Remove(old);

        var rows = new List<BrowseRowViewModel>();
        void Add(string title, IReadOnlyList<Recommendation> items)
        {
            var cards = items.Where(r => r.Item.Kind == BrowseKind.Movie ? Movies : Shows)
                             .Select(r => new BrowseItemViewModel(r.Item, r.Reason)).ToList();
            if (cards.Count > 0) rows.Add(new BrowseRowViewModel(title, new(cards), OpenCommand, NotInterestedCommand));
        }
        Add("Recommended movies", set.Movies);
        Add("Recommended shows", set.Shows);
        foreach (var row in set.Because) Add(row.Title, row.Items);

        for (var i = 0; i < rows.Count; i++) Rows.Insert(i, rows[i]);
        if (rows.Count > 0) _log.LogDebug("Showing {Count} recommendation row(s)", rows.Count);
        UpdateBadges();
        LoadPosters(rows.SelectMany(r => r.Items));
    }

    /// <summary>Right click, Not interested: gone from every recommendation row now, and for good.</summary>
    [RelayCommand]
    private async Task NotInterested(BrowseItemViewModel? card)
    {
        if (card is null) return;
        var (kind, id) = (card.Info.Kind, card.Info.TmdbId);
        foreach (var row in Rows.Where(r => r.IsRecommendation).ToList())
        {
            foreach (var match in row.Items.Where(c => c.Info.Kind == kind && c.Info.TmdbId == id).ToList()) row.Items.Remove(match);
            if (row.Items.Count == 0) Rows.Remove(row);
        }

        try
        {
            await _recommendations.HideAsync(kind, id);
            WeakReferenceMessenger.Default.Send(new NoticeMessage($"You won't see {card.Title} in recommendations again"));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Hiding a recommendation failed");
            WeakReferenceMessenger.Default.Send(new NoticeMessage("Couldn't save that. It may come back next time."));
        }
    }

    // ------------------------------------------------------------------ search

    partial void OnSearchTextChanged(string value)
    {
        _searchDelay.Stop();
        if (string.IsNullOrWhiteSpace(value))
        {
            _searchCts?.Cancel();
            IsSearchMode = false;
            SearchResults = [];
            SearchStatus = null;
            return;
        }
        _searchDelay.Start();
    }

    /// <summary>Enter in the search box: search now rather than after the pause.</summary>
    [RelayCommand]
    private async Task SearchNow()
    {
        _searchDelay.Stop();
        await SearchAsync();
    }

    private async Task SearchAsync()
    {
        var query = SearchText.Trim();
        if (query.Length == 0 || !_browse.IsAvailable) return;

        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        IsSearchMode = true;
        SearchStatus = "Searching…";
        try
        {
            var results = await _browse.SearchAsync(query, 1, cts.Token);
            if (cts.IsCancellationRequested) return;
            SearchResults = ToCards(results);
            SearchStatus = SearchResults.Count == 0 ? $"Nothing found for \"{query}\"." : null;
            UpdateBadges();
            LoadPosters(SearchResults);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log.LogInformation("Browse search failed: {Reason}", ex.Message);
            if (!cts.IsCancellationRequested) SearchStatus = "Couldn't reach TMDB. Check your internet connection.";
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    // ------------------------------------------------------------------ cards

    [RelayCommand]
    private Task Open(BrowseItemViewModel? item) =>
        item is null ? Task.CompletedTask : _navigation.NavigateToAsync<BrowseDetailViewModel>(item.Info);

    /// <summary>Cards for the kinds that can be downloaded: no shows without Sonarr, no movies without Radarr.</summary>
    private List<BrowseItemViewModel> ToCards(IEnumerable<BrowseItem> items) =>
        items.Where(i => i.Kind == BrowseKind.Movie ? Movies : Shows).Select(i => new BrowseItemViewModel(i)).ToList();

    private IEnumerable<BrowseItemViewModel> AllCards() => Rows.SelectMany(r => r.Items).Concat(SearchResults);

    private async void LoadPosters(IEnumerable<BrowseItemViewModel> cards)
    {
        foreach (var card in cards.Where(c => c.PosterPath is null && c.Info.PosterPath is not null).ToList())
        {
            await _posterSlots.WaitAsync();
            _ = LoadPosterAsync(card);
        }
    }

    private async Task LoadPosterAsync(BrowseItemViewModel card)
    {
        try { card.PosterPath = await _browse.GetPosterAsync(card.Info.Kind, card.Info.TmdbId, card.Info.PosterPath); }
        catch (Exception ex) { _log.LogDebug("Browse poster failed: {Reason}", ex.Message); }
        finally { _posterSlots.Release(); }
    }

    private async Task RefreshBadgesAsync()
    {
        try { _library = await _reader.GetTmdbIdsAsync(); }
        catch (Exception ex) { _log.LogDebug("Reading library ids failed: {Reason}", ex.Message); }
        UpdateBadges();
    }

    /// <summary>"In library" from the database, "Downloading 42%" from the queue.</summary>
    private void UpdateBadges()
    {
        var downloading = _queueItems
            .Where(q => q.TmdbId is not null)
            .GroupBy(q => (q.App == ArrApp.Radarr ? BrowseKind.Movie : BrowseKind.Show, q.TmdbId!.Value))
            .ToDictionary(g => g.Key, g => g.Average(q => q.Progress));

        foreach (var card in AllCards())
        {
            var inLibrary = (card.Info.Kind == BrowseKind.Movie ? _library.Movies : _library.Shows).Contains(card.Info.TmdbId);
            card.IsInLibrary = inLibrary;
            card.Badge = inLibrary ? "In library"
                : downloading.TryGetValue((card.Info.Kind, card.Info.TmdbId), out var progress)
                    ? ArrRules.Describe(new DownloadStatus(RequestState.Downloading, progress))
                    : null;
        }
    }

    // ------------------------------------------------------------------ queue

    private bool _refreshingQueue;

    private async Task RefreshQueueAsync()
    {
        if (_refreshingQueue) return;
        _refreshingQueue = true;
        try
        {
            _queueItems = await _downloads.GetQueueAsync();
            QueueMessage = null;
        }
        catch (ArrException ex)
        {
            QueueMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Reading the download queue failed");
            QueueMessage = "Couldn't read the download queue.";
        }
        finally { _refreshingQueue = false; }

        Queue.Clear();
        foreach (var item in _queueItems) Queue.Add(new QueueItemViewModel(item));
        HasQueue = Queue.Count > 0;
        UpdateBadges();
    }
}
