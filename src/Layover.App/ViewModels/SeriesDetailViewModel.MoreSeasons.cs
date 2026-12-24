using System.Globalization;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.ViewModels.Items;
using Layover.Core.Downloads;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>A season Sonarr is getting that isn't in the library yet: "Season 3 · Downloading 42%".</summary>
public sealed record RequestedSeasonChip(int Number, string Text)
{
    // What screen readers announce for the list item
    public override string ToString() => Text;
}

/// <summary>
/// "Get more seasons" on the show page: while online with Sonarr set up, the seasons TMDB lists that the library
/// is missing can be ticked and requested, and seasons on their way show as dimmed chips. Offline, none of it
/// shows and the page looks as it always did.
/// </summary>
public partial class SeriesDetailViewModel
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    // TMDB's season lists, kept for the session (never stored, so nothing stale shows offline)
    private static readonly Dictionary<int, BrowseDetails> TmdbShows = [];

    private readonly IDownloadService _downloads;
    private readonly IBrowseService _browse;
    private readonly INavigationService _navigation;
    private readonly DispatcherTimer _poll = new() { Interval = PollInterval };
    private BrowseDetails? _tmdb;
    private DownloadStatus _sonarr = DownloadStatus.None;
    private int _loadVersion;

    /// <summary>The tick boxes for missing seasons, with the Download button.</summary>
    public SeasonRequestViewModel MoreSeasons { get; }

    /// <summary>Missing seasons can be requested: the "Get more seasons" chip shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMoreSeasonsPanel))]
    private bool _canGetMoreSeasons;

    /// <summary>The chip was pressed, so the tick boxes show under the season chips.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMoreSeasonsPanel))]
    private bool _isMoreSeasonsOpen;

    public bool ShowMoreSeasonsPanel => CanGetMoreSeasons && IsMoreSeasonsOpen;

    /// <summary>Seasons Sonarr is getting that aren't (all) in the library yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRequestedSeasons))]
    [NotifyCanExecuteChangedFor(nameof(StopDownloadingCommand))]
    private IReadOnlyList<RequestedSeasonChip> _requestedSeasons = [];

    public bool HasRequestedSeasons => RequestedSeasons.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopDownloadingCommand))]
    private bool _isRequestBusy;

    partial void OnIsRequestBusyChanged(bool value) => MoreSeasons.IsEnabled = !value;

    [RelayCommand]
    private void ToggleMoreSeasons() => IsMoreSeasonsOpen = !IsMoreSeasonsOpen;

    /// <summary>
    /// Fetches TMDB's seasons (once a session) and what Sonarr is doing, then works out what to offer. Does
    /// nothing visible offline, without Sonarr, or for a show not matched on TMDB.
    /// </summary>
    private async Task LoadMoreSeasonsAsync()
    {
        var version = ++_loadVersion;
        if (Series is not { TmdbId: { } tmdbId } || !_downloads.IsConfigured(ArrApp.Sonarr) || !NetworkInterface.GetIsNetworkAvailable())
        {
            HideMoreSeasons();
            return;
        }

        if (!TmdbShows.TryGetValue(tmdbId, out var tmdb))
        {
            try { tmdb = await _browse.GetDetailsAsync(BrowseKind.Show, tmdbId); }
            catch (Exception ex) { Log.LogDebug("TMDB seasons for the show page failed: {Reason}", ex.Message); }
            if (version != _loadVersion) return;
            if (tmdb is null) { HideMoreSeasons(); return; }
            TmdbShows[tmdbId] = tmdb;
        }
        _tmdb = tmdb.TvdbId is null ? null : tmdb;   // Sonarr needs TheTVDB id
        await RefreshSonarrAsync(version);
    }

    /// <summary>Asks Sonarr what it is doing with the show, then updates the chips. Also the 5 second poll.</summary>
    private async Task RefreshSonarrAsync() => await RefreshSonarrAsync(_loadVersion);

    private async Task RefreshSonarrAsync(int version)
    {
        if (_tmdb is not { TvdbId: { } tvdbId }) { HideMoreSeasons(); return; }
        DownloadStatus status;
        try { status = await _downloads.GetSeriesStatusAsync(tvdbId); }
        catch (ArrException ex)
        {
            // Still offer the seasons; asking for them says what is wrong with Sonarr
            Log.LogDebug("Sonarr status for the show page failed: {Reason}", ex.Message);
            status = DownloadStatus.None;
        }
        if (version != _loadVersion) return;
        _sonarr = status;
        ApplyMoreSeasons();
    }

    private void ApplyMoreSeasons()
    {
        if (Series is null || _tmdb?.Seasons is not { } tmdbSeasons) { HideMoreSeasons(); return; }

        var missing = MissingSeasons.Find(Series.Seasons, tmdbSeasons, _tmdb.LastAired);
        var monitored = (_sonarr.MonitoredSeasons ?? []).ToHashSet();
        var downloading = _sonarr.SeasonsDownloading ?? new Dictionary<int, double>();

        MoreSeasons.Update(missing.Where(m => !monitored.Contains(m.Number)).Select(m => (m.Number, m.Label)));
        RequestedSeasons = missing.Where(m => monitored.Contains(m.Number))
            .Select(m => new RequestedSeasonChip(m.Number, downloading.TryGetValue(m.Number, out var p)
                ? string.Create(CultureInfo.InvariantCulture, $"{m.Name} · Downloading {ArrRules.Percent(p)}%")
                : $"{m.Name} · Requested"))
            .ToList();
        CanGetMoreSeasons = MoreSeasons.HasOptions;
        if (!CanGetMoreSeasons) IsMoreSeasonsOpen = false;

        // Only poll while something is on its way and the page is on screen
        if (HasRequestedSeasons && _navigation.Current == this) _poll.Start();
        else _poll.Stop();
    }

    private void HideMoreSeasons()
    {
        _poll.Stop();
        MoreSeasons.Clear();
        CanGetMoreSeasons = false;
        IsMoreSeasonsOpen = false;
        RequestedSeasons = [];
    }

    private void OnNavigated(object? sender, EventArgs e)
    {
        if (_navigation.Current == this) { if (HasRequestedSeasons) _poll.Start(); }
        else _poll.Stop();
    }

    /// <summary>The panel's Download button, with the ticked seasons.</summary>
    private async Task RequestSeasonsAsync(IReadOnlyList<int> picked)
    {
        if (Series is null || _tmdb is not { TvdbId: { } tvdbId } || IsRequestBusy) return;
        IsRequestBusy = true;
        try
        {
            var outcome = await _downloads.RequestLibrarySeasonsAsync(tvdbId, Series.FolderPath, picked);
            if (outcome.Ok)
            {
                WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome.Message));
                IsMoreSeasonsOpen = false;
            }
            else MoreSeasons.Message = outcome.Message;
        }
        catch (ArrException ex)
        {
            MoreSeasons.Message = ex.Message;
        }
        finally { IsRequestBusy = false; }
        await RefreshSonarrAsync();
    }

    private bool CanStopDownloading() => HasRequestedSeasons && !IsRequestBusy;

    /// <summary>Stops the seasons that haven't finished, keeping the show and everything already in the library.</summary>
    [RelayCommand(CanExecute = nameof(CanStopDownloading))]
    private async Task StopDownloading()
    {
        if (Series is null || _tmdb is not { TvdbId: { } tvdbId }) return;
        if (!Dialogs.Confirm("Stop downloading",
                $"Stop the seasons of {Series.Title} that haven't finished downloading? Downloads in progress stop and " +
                "their partial files are deleted. Episodes already in your library stay, and you can ask for those seasons again later."))
            return;

        IsRequestBusy = true;
        try
        {
            var outcome = await _downloads.CancelSeriesAsync(tvdbId);
            WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome switch
            {
                { Cancelled: false } => $"{Series.Title} wasn't in Sonarr",
                { SeasonsStopped: [0] } => $"Stopped the specials of {Series.Title}",
                { SeasonsStopped: [var only] } => $"Stopped season {only} of {Series.Title}",
                { SeasonsStopped: [] } => $"Stopped the downloads of {Series.Title}",
                { SeasonsStopped.Count: var n } => $"Stopped {n} seasons of {Series.Title}",
                _ => $"Stopped downloading {Series.Title}",
            }));
        }
        catch (ArrException ex)
        {
            Dialogs.ShowError("Couldn't stop the downloads", ex.Message);
        }
        finally { IsRequestBusy = false; }
        await RefreshSonarrAsync();
    }
}
