using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>
/// A movie or show found on Browse, with one button whose state follows Radarr or Sonarr:
/// Download, Requested, Downloading 42%, then In library once Layover has scanned the file.
/// </summary>
public partial class BrowseDetailViewModel : ObservableObject, INavigationAware
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    private readonly IBrowseService _browse;
    private readonly IDownloadService _downloads;
    private readonly ILibraryReader _reader;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly ISettingsService _settings;
    private readonly ILogger<BrowseDetailViewModel> _log;
    private readonly DispatcherTimer _poll = new() { Interval = PollInterval };
    private BrowseItem? _item;
    private BrowseDetails? _details;

    public BrowseDetailViewModel(IBrowseService browse, IDownloadService downloads, ILibraryReader reader,
                                 INavigationService navigation, IDialogService dialogs, ISettingsService settings,
                                 ILogger<BrowseDetailViewModel> log)
    {
        _dialogs = dialogs;
        _settings = settings;
        _browse = browse;
        _downloads = downloads;
        _reader = reader;
        _navigation = navigation;
        _log = log;
        _poll.Tick += async (_, _) => await RefreshStateAsync();
        WeakEventManager<INavigationService, EventArgs>.AddHandler(navigation, nameof(INavigationService.Navigated), OnNavigated);

        SeasonChoices =
        [
            new(SeasonChoice.All, "All seasons"),
            new(SeasonChoice.First, "First season"),
            new(SeasonChoice.Latest, "Latest season"),
            new(SeasonChoice.Picked, "Choose seasons…"),
        ];
        _selectedSeasonChoice = SeasonChoices[0];
        MoreSeasons = new SeasonRequestViewModel("Download more seasons", RequestMoreSeasonsAsync);
    }

    // ------------------------------------------------------------------ what's shown

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _metaLine = "";
    [ObservableProperty] private string? _genres;
    [ObservableProperty] private string? _tagline;
    [ObservableProperty] private string? _overview;
    [ObservableProperty] private string? _posterPath;
    [ObservableProperty] private string? _backdropPath;
    [ObservableProperty] private bool _isShow;
    [ObservableProperty] private bool _isLoading = true;

    /// <summary>The page couldn't load (offline, or TMDB lost the title).</summary>
    [ObservableProperty] private string? _loadError;

    public string PlaceholderGlyph => IsShow ? "\uE7F4" : "\uE8B2";

    public IReadOnlyList<SeasonChoiceOption> SeasonChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSeasonPicker))]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand))]
    private SeasonChoiceOption _selectedSeasonChoice;

    public IReadOnlyList<SeasonOptionViewModel> Seasons { get; private set; } = [];

    public bool ShowSeasonPicker => CanRequest && IsShow && SelectedSeasonChoice.Choice == SeasonChoice.Picked;

    /// <summary>For a show Sonarr already has: the seasons it isn't downloading yet, to tick and add.</summary>
    public SeasonRequestViewModel MoreSeasons { get; }

    public bool CanRequestMore => IsAppReady && IsShow && MoreSeasons.HasOptions;

    // ------------------------------------------------------------------ profile and languages

    /// <summary>Radarr's or Sonarr's quality profiles, loaded once the app answers.</summary>
    [ObservableProperty]
    private IReadOnlyList<ArrProfile> _profiles = [];

    /// <summary>
    /// The profile this request uses: "Layover Korean" for a Korean title when the language rules are set up,
    /// otherwise the one chosen in Settings.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileNote))]
    private ArrProfile? _selectedProfile;

    public bool HasProfiles => Profiles.Count > 1;

    /// <summary>Picked before downloading; once requested, the profile is Radarr's or Sonarr's business.</summary>
    public bool ShowProfileChoice => HasProfiles && CanRequest;
    public bool ShowProfileNote => CanRequest && ProfileNote is not null;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(CanRequest) or nameof(Profiles) or nameof(ProfileNote))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowProfileChoice)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowProfileNote)));
        }
    }

    /// <summary>"Korean audio, English subtitles" when a Layover language profile is picked.</summary>
    public string? ProfileNote =>
        SelectedProfile is { } p && LanguageRules.ProfileLanguages.FirstOrDefault(l => LanguageRules.ProfileName(l) == p.Name) is { } language
            ? "Prefers " + DownloadLanguage.Describe(language, _settings.Current.DownloadAudio, _settings.Current.DownloadSubtitleLanguage)
            : _details is not null && DownloadLanguage.ProfileLanguage(_details.OriginalLanguage) is { } wanted
                ? $"Tip: set up language rules in Settings, under Downloads, to prefer the right audio and subtitles for {ReleaseLanguageHints.NameOf(wanted)} titles."
                : null;

    private RequestOptions Options => new(SelectedProfile?.Id,
        Anime: IsShow && _details is not null && DownloadLanguage.UseAnimeType(_details.OriginalLanguage, _details.IsAnimation));

    private async Task LoadProfilesAsync()
    {
        if (Profiles.Count > 0 || _details is null) return;
        var app = IsShow ? ArrApp.Sonarr : ArrApp.Radarr;
        try
        {
            var options = await _downloads.GetOptionsAsync(app);
            var s = _settings.Current;
            var saved = ArrRules.PickProfile(options.Profiles, app == ArrApp.Radarr ? s.RadarrQualityProfileId : s.SonarrQualityProfileId);
            var language = DownloadLanguage.ProfileLanguage(_details.OriginalLanguage);
            var ours = language is null ? null : options.Profiles.FirstOrDefault(p => p.Name == LanguageRules.ProfileName(language));
            Profiles = options.Profiles;
            SelectedProfile = ours ?? saved;
            OnPropertyChanged(nameof(HasProfiles));
        }
        catch (ArrException ex)
        {
            _log.LogDebug("Loading profiles for Browse failed: {Reason}", ex.Message);
        }
    }

    /// <summary>
    /// Opens the release list to pick one by hand: useful when the automatic pick keeps arriving with the wrong
    /// subtitles. The title is added to Radarr or Sonarr first if needed, without searching.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanChooseRelease))]
    private async Task ChooseRelease()
    {
        if (_item is null || _details is null) return;
        var app = IsShow ? ArrApp.Sonarr : ArrApp.Radarr;
        var id = IsShow ? _details.TvdbId!.Value : _item.TmdbId;
        var seasons = IsShow
            ? (_details.Seasons ?? []).OrderBy(s => s.Number == 0).ThenBy(s => s.Number)
                .Select(s => new ReleaseSeasonOption(s.Number, new SeasonOptionViewModel(s).Label)).ToList()
            : null;
        if (_dialogs.ChooseRelease(app, id, _details.Title, seasons, Options) is { } message)
        {
            WeakReferenceMessenger.Default.Send(new NoticeMessage(message));
            await RefreshStateAsync();
            _poll.Start();
        }
        else await RefreshStateAsync();   // searching may have added the title quietly
    }

    private bool CanChooseRelease() => IsAppReady && !IsBusy && (!IsInLibrary || IsShow);

    // ------------------------------------------------------------------ state

    /// <summary>The matching library movie or show, once Layover has it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInLibrary), nameof(CanRequest), nameof(ShowSeasonPicker), nameof(ShowSeasonChoice), nameof(ShowRequestButton), nameof(CanCancel))]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand), nameof(CancelRequestCommand), nameof(ChooseReleaseCommand))]
    private int? _libraryId;

    public bool IsInLibrary => LibraryId is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequest), nameof(ShowSeasonPicker), nameof(ShowSeasonChoice), nameof(StateText), nameof(IsDownloading), nameof(ShowRequestButton), nameof(CanCancel), nameof(CanRequestMore))]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand), nameof(CancelRequestCommand), nameof(ChooseReleaseCommand))]
    private DownloadStatus _status = DownloadStatus.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequest), nameof(ShowSeasonPicker), nameof(ShowSeasonChoice), nameof(CanCancel), nameof(StateText), nameof(CanRequestMore))]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand), nameof(CancelRequestCommand), nameof(ChooseReleaseCommand))]
    private bool _isBusy;

    /// <summary>A request (not a cancel) is on its way, for the "Requesting…" wording.</summary>
    private bool _isRequesting;

    /// <summary>Radarr or Sonarr (whichever this title needs) is set up and answered.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRequest), nameof(ShowSeasonPicker), nameof(ShowSeasonChoice), nameof(ShowRequestButton), nameof(CanCancel), nameof(CanRequestMore))]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand), nameof(CancelRequestCommand), nameof(ChooseReleaseCommand))]
    private bool _isAppReady;

    /// <summary>Under the button: errors, "Waiting for a release", "4 of 10 episodes".</summary>
    [ObservableProperty]
    private string? _stateDetail;

    public bool CanRequest => IsAppReady && !IsInLibrary && !IsBusy && Status.State == RequestState.NotRequested;
    public bool ShowSeasonChoice => IsShow && CanRequest;

    /// <summary>
    /// Requested or downloading, and not finished: the request can be taken back. A show already in the library
    /// can still stop getting more episodes.
    /// </summary>
    public bool CanCancel => IsAppReady && !IsBusy
                             && (Status.State is RequestState.Requested or RequestState.Downloading)
                             && (!IsInLibrary || IsShow);

    /// <summary>
    /// The download button: hidden once the title is in the library, except while a show is still downloading
    /// more episodes. Disabled (showing the state) once requested.
    /// </summary>
    public bool ShowRequestButton => IsAppReady && (!IsInLibrary || Status.State == RequestState.Downloading);
    public bool IsDownloading => Status.State == RequestState.Downloading;

    /// <summary>The button text: Download, Requested, Downloading 42%, Downloaded.</summary>
    public string StateText => _isRequesting ? "Requesting…" : ArrRules.Describe(Status);

    private string AppName => ArrRules.Name(IsShow ? ArrApp.Sonarr : ArrApp.Radarr);

    // ------------------------------------------------------------------ loading

    public async Task OnNavigatedToAsync(object? parameter)
    {
        if (parameter is not BrowseItem item) return;
        _item = item;
        IsShow = item.Kind == BrowseKind.Show;
        OnPropertyChanged(nameof(PlaceholderGlyph));
        Title = item.Title;
        Overview = item.Overview;
        MetaLine = item.Year?.ToString() ?? "";
        _ = LoadPosterAsync(item.PosterPath);

        try
        {
            _details = await _browse.GetDetailsAsync(item.Kind, item.TmdbId);
        }
        catch (Exception ex)
        {
            _log.LogInformation("Browse details failed: {Reason}", ex.Message);
        }
        IsLoading = false;

        if (_details is null)
        {
            LoadError = "Couldn't load the details from TMDB. Check your internet connection.";
        }
        else
        {
            Show(_details);
        }

        await RefreshStateAsync();
        if (_navigation.Current == this) _poll.Start();
    }

    private void Show(BrowseDetails d)
    {
        Title = d.Title;
        Tagline = d.Tagline;
        Overview = d.Overview ?? Overview;
        Genres = d.Genres.Count > 0 ? string.Join(", ", d.Genres) : null;

        var seasons = d.Seasons?.Where(s => s.Number > 0).ToList() ?? [];
        MetaLine = DisplayText.JoinParts(
            d.Year?.ToString(),
            DisplayText.Runtime(d.RuntimeMinutes),
            IsShow && seasons.Count > 0 ? ShellViewModel.Count(seasons.Count, "season") : null,
            d.Certification,
            DisplayText.Rating(d.Rating));

        Seasons = (d.Seasons ?? []).Select(s => new SeasonOptionViewModel(s)).ToList();
        OnPropertyChanged(nameof(Seasons));
        UpdateMoreSeasons();
        if (d.PosterPath != _item?.PosterPath) _ = LoadPosterAsync(d.PosterPath);
        _ = LoadBackdropAsync(d.BackdropPath);
    }

    partial void OnStatusChanged(DownloadStatus value) => UpdateMoreSeasons();

    partial void OnIsBusyChanged(bool value) => MoreSeasons.IsEnabled = !value;

    /// <summary>
    /// The TMDB seasons Sonarr isn't monitoring, numbered seasons first and specials last. The panel only rebuilds
    /// when that list changes, so the 5 second poll doesn't clear the user's ticks.
    /// </summary>
    private void UpdateMoreSeasons()
    {
        var monitored = Status.MonitoredSeasons;
        var more = monitored is null || _details?.Seasons is not { } all
            ? []
            : all.Where(s => !monitored.Contains(s.Number)).OrderBy(s => s.Number == 0).ThenBy(s => s.Number).ToList();
        MoreSeasons.Update(more.Select(s => new SeasonOptionViewModel(s)).Select(o => (o.Number, o.Label)));
        OnPropertyChanged(nameof(CanRequestMore));
    }

    private async Task LoadPosterAsync(string? path)
    {
        if (_item is null || path is null) return;
        try { PosterPath = await _browse.GetPosterAsync(_item.Kind, _item.TmdbId, path) ?? PosterPath; }
        catch (Exception ex) { _log.LogDebug("Browse poster failed: {Reason}", ex.Message); }
    }

    private async Task LoadBackdropAsync(string? path)
    {
        if (_item is null || path is null) return;
        try { BackdropPath = await _browse.GetBackdropAsync(_item.Kind, _item.TmdbId, path); }
        catch (Exception ex) { _log.LogDebug("Browse backdrop failed: {Reason}", ex.Message); }
    }

    private void OnNavigated(object? sender, EventArgs e)
    {
        if (_navigation.Current == this && _item is not null)
        {
            _poll.Start();
            _ = RefreshStateAsync();
        }
        else _poll.Stop();
    }

    /// <summary>Checks the library first (that's the end state), then asks Radarr or Sonarr.</summary>
    private async Task RefreshStateAsync()
    {
        if (_item is null) return;
        var kind = IsShow ? LibraryItemKind.Series : LibraryItemKind.Movie;
        try { LibraryId = await _reader.FindByTmdbIdAsync(kind, _item.TmdbId); }
        catch (Exception ex) { _log.LogDebug("Library lookup failed: {Reason}", ex.Message); }

        if (IsInLibrary)
        {
            // A show can be in the library and still be downloading more seasons; keep showing that
            StateDetail = null;
            if (!IsShow) { _poll.Stop(); return; }
        }

        var app = IsShow ? ArrApp.Sonarr : ArrApp.Radarr;
        if (!_downloads.IsConfigured(app))
        {
            IsAppReady = false;
            StateDetail = IsInLibrary ? null : $"Set up {AppName} in Settings, under Downloads, to download {(IsShow ? "shows" : "movies")}.";
            return;
        }
        if (IsShow && _details is { TvdbId: null })
        {
            IsAppReady = false;
            StateDetail = IsInLibrary ? null : "TMDB doesn't list this show on TheTVDB, which Sonarr needs, so it can't be requested.";
            return;
        }
        if (_details is null) return;

        try
        {
            Status = IsShow
                ? await _downloads.GetSeriesStatusAsync(_details.TvdbId!.Value)
                : await _downloads.GetMovieStatusAsync(_item.TmdbId);
            IsAppReady = true;
            _ = LoadProfilesAsync();
            if (!IsInLibrary)
                StateDetail = Status.State switch
                {
                    RequestState.Downloaded => $"{AppName} has it. It shows up in your library after the next scan.",
                    _ => Status.Detail,
                };
            else if (IsShow && Status.State == RequestState.Downloading)
                StateDetail = Status.Detail;
        }
        catch (ArrException ex)
        {
            IsAppReady = false;
            StateDetail = ex.Message;
        }
    }

    // ------------------------------------------------------------------ actions

    [RelayCommand(CanExecute = nameof(CanRequest))]
    private async Task Request()
    {
        if (_item is null || _details is null) return;
        _isRequesting = true;
        IsBusy = true;
        StateDetail = null;
        try
        {
            AddOutcome outcome;
            if (IsShow)
            {
                var picked = Seasons.Where(s => s.IsChecked).Select(s => s.Number).ToList();
                if (SelectedSeasonChoice.Choice == SeasonChoice.Picked && picked.Count == 0)
                {
                    StateDetail = "Tick at least one season.";
                    return;
                }
                outcome = await _downloads.AddSeriesAsync(_details.TvdbId!.Value, SelectedSeasonChoice.Choice, picked, Options);
            }
            else outcome = await _downloads.AddMovieAsync(_item.TmdbId, Options);

            if (outcome.Ok)
            {
                WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome.Result == AddResult.Added
                    ? $"Requested {_details.Title}"
                    : $"{_details.Title} was already requested"));
                await RefreshStateAsync();
                _poll.Start();
            }
            else StateDetail = outcome.Message;
        }
        catch (ArrException ex)
        {
            StateDetail = ex.Message;
        }
        finally
        {
            _isRequesting = false;
            IsBusy = false;
        }
    }

    /// <summary>The panel's Download button, with the ticked seasons.</summary>
    private async Task RequestMoreSeasonsAsync(IReadOnlyList<int> picked)
    {
        if (_details is not { TvdbId: { } tvdbId } || IsBusy) return;
        IsBusy = true;
        StateDetail = null;
        try
        {
            var outcome = await _downloads.AddSeasonsAsync(tvdbId, picked);
            if (outcome.Ok) WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome.Message));
            else MoreSeasons.Message = outcome.Message;
            await RefreshStateAsync();
            _poll.Start();
        }
        catch (ArrException ex)
        {
            MoreSeasons.Message = ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private async Task CancelRequest()
    {
        if (_item is null || _details is null) return;
        var downloading = Status.State == RequestState.Downloading;
        var question = IsShow && IsInLibrary
            ? $"Stop the seasons of {_details.Title} that haven't finished downloading?" +
              $"{(downloading ? " Downloads in progress stop and their partial files are deleted." : "")}" +
              " Episodes already in your library stay, and you can ask for those seasons again later."
            : $"Remove {_details.Title} from {AppName}?{(downloading ? " Its download stops and the partial file is deleted." : "")}" +
              $" {(IsShow ? "Episodes already in your library stay." : "Nothing in your library is deleted.")}";
        if (!_dialogs.Confirm("Cancel request", question)) return;

        IsBusy = true;
        StateDetail = null;
        try
        {
            var outcome = IsShow
                ? await _downloads.CancelSeriesAsync(_details.TvdbId!.Value)
                : await _downloads.CancelMovieAsync(_item.TmdbId);
            WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome switch
            {
                { Cancelled: false } => $"{_details.Title} wasn't in {AppName}",
                { SeasonsStopped: [0] } => $"Stopped the specials of {_details.Title}",
                { SeasonsStopped: [var only] } => $"Stopped season {only} of {_details.Title}",
                { SeasonsStopped: [] } => $"Stopped the downloads of {_details.Title}",
                { SeasonsStopped.Count: var n } => $"Stopped {n} seasons of {_details.Title}",
                _ => $"Cancelled {_details.Title}",
            }));
            await RefreshStateAsync();
        }
        catch (ArrException ex)
        {
            StateDetail = ex.Message;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private Task OpenInLibrary() => LibraryId switch
    {
        { } id when IsShow => _navigation.NavigateToAsync<SeriesDetailViewModel>(id),
        { } id => _navigation.NavigateToAsync<MovieDetailViewModel>(id),
        _ => Task.CompletedTask,
    };
}
