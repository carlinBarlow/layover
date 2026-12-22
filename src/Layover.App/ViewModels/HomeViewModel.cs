using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Playback;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

/// <summary>Home: Continue Watching, Next Up, Recently Added Movies and Recently Added Episodes. Empty rows are hidden.</summary>
public partial class HomeViewModel : ObservableObject, INavigationAware
{
    private readonly ILibraryReader _reader;
    private readonly INavigationService _navigation;
    private readonly IPlaybackLauncher _player;
    private readonly IPlaybackStateService _playback;

    public HomeViewModel(ILibraryReader reader, INavigationService navigation, IPlaybackLauncher player,
                         IPlaybackStateService playback, LibraryActions actions)
    {
        _reader = reader;
        _navigation = navigation;
        _player = player;
        _playback = playback;
        Actions = actions;
        WeakReferenceMessenger.Default.Register<HomeViewModel, LibraryChangedMessage>(this, static (vm, msg) => { _ = vm.LoadAsync(); });
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContinueWatching))]
    private IReadOnlyList<WideItemViewModel> _continueWatching = [];

    /// <summary>Flight Queue and collection actions for the cards' right click menus.</summary>
    public LibraryActions Actions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFlightQueue))]
    private IReadOnlyList<WideItemViewModel> _flightQueue = [];

    public bool HasFlightQueue => FlightQueue.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNextUp))]
    private IReadOnlyList<WideItemViewModel> _nextUp = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentMovies))]
    private IReadOnlyList<PosterItemViewModel> _recentMovies = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentEpisodes))]
    private IReadOnlyList<WideItemViewModel> _recentEpisodes = [];

    /// <summary>Nothing set up yet (no library folders): show the getting started message.</summary>
    [ObservableProperty]
    private bool _showGetStarted;

    /// <summary>Folders are added but nothing is in them (or the first scan is still running).</summary>
    [ObservableProperty]
    private bool _showNothingYet;

    [ObservableProperty]
    private bool _showRows;

    public bool HasContinueWatching => ContinueWatching.Count > 0;
    public bool HasNextUp => NextUp.Count > 0;
    public bool HasRecentMovies => RecentMovies.Count > 0;
    public bool HasRecentEpisodes => RecentEpisodes.Count > 0;

    public Task OnNavigatedToAsync(object? parameter) => LoadAsync();

    private async Task LoadAsync()
    {
        var home = await _reader.GetHomeAsync();
        ContinueWatching = home.ContinueWatching.Select(c => new WideItemViewModel(c)).ToList();
        NextUp = home.NextUp.Select(c => new WideItemViewModel(c)).ToList();
        FlightQueue = home.FlightQueue.Select(c => new WideItemViewModel(c)).ToList();
        RecentMovies = home.RecentMovies.Select(c => new PosterItemViewModel(c)).ToList();
        RecentEpisodes = home.RecentEpisodes.Select(c => new WideItemViewModel(c)).ToList();

        var anything = HasContinueWatching || HasFlightQueue || HasNextUp || HasRecentMovies || HasRecentEpisodes;
        ShowGetStarted = !home.HasLibraries;
        ShowNothingYet = home.HasLibraries && !anything;
        ShowRows = anything;
    }

    /// <summary>
    /// Posters open their page. Wide cards (Continue Watching, new episodes) play straight away, resuming where
    /// they were left; their right click menu leads to the page instead.
    /// </summary>
    [RelayCommand]
    private Task Open(object? item) => item switch
    {
        PosterItemViewModel { Kind: LibraryItemKind.Movie } p => _navigation.NavigateToAsync<MovieDetailViewModel>(p.Id),
        PosterItemViewModel { Kind: LibraryItemKind.Series } p => _navigation.NavigateToAsync<SeriesDetailViewModel>(p.Id),
        WideItemViewModel w => _player.PlayAsync(w.MediaKind, w.Info.Id),
        _ => Task.CompletedTask,
    };

    /// <summary>From a wide card's menu: also the way to clear something out of Continue Watching.</summary>
    [RelayCommand]
    private async Task MarkWatched(WideItemViewModel? item)
    {
        if (item is null) return;
        await _playback.SetWatchedAsync(item.MediaKind, item.Info.Id, true);
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());   // this page reloads too
    }

    /// <summary>"Go to movie" / "Go to show" from a wide card's menu.</summary>
    [RelayCommand]
    private Task ShowDetails(WideItemViewModel? item) => item switch
    {
        { Info.Kind: LibraryItemKind.Movie } w => _navigation.NavigateToAsync<MovieDetailViewModel>(w.Info.Id),
        { Info.SeriesId: { } seriesId } => _navigation.NavigateToAsync<SeriesDetailViewModel>(seriesId),
        _ => Task.CompletedTask,
    };
}
