using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Controls;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

public enum ShellSection { None, Home, Movies, TvShows, Collections, Browse, Settings }

/// <summary>The main window: nav rail, the page on screen, back navigation and the scan status pill.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ILibraryScanner _scanner;
    private readonly IMetadataService _metadata;
    private readonly ISettingsService _settings;
    private readonly IImageCache _images;
    private readonly IDownloadService _downloads;
    private readonly ILogger<ShellViewModel> _log;
    private readonly DispatcherTimer _hideStatusTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly Queue<string> _waitingNotices = new();

    [ObservableProperty]
    private ObservableObject? _currentPage;

    [ObservableProperty]
    private ShellSection _activeSection;

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isScanStatusVisible;

    [ObservableProperty]
    private string _scanStatusText = "";

    /// <summary>The Ctrl+K search panel.</summary>
    public SearchViewModel Search { get; }

    public ShellViewModel(INavigationService navigation, ILibraryScanner scanner, IMetadataService metadata,
                          ISettingsService settings, IImageCache images, SearchViewModel search,
                          IDownloadService downloads, ILogger<ShellViewModel> log)
    {
        _downloads = downloads;
        _isBrowseVisible = downloads.AnyConfigured;
        _isOnline = NetworkInterface.GetIsNetworkAvailable();
        NetworkChange.NetworkAvailabilityChanged += (_, e) => OnUiThread(() => IsOnline = e.IsAvailable);
        Search = search;
        _navigation = navigation;
        _scanner = scanner;
        _metadata = metadata;
        _settings = settings;
        _images = images;
        _log = log;

        _navigation.Navigated += (_, _) =>
        {
            CurrentPage = _navigation.Current;
            ActiveSection = _navigation.Root switch
            {
                HomeViewModel => ShellSection.Home,
                MoviesViewModel => ShellSection.Movies,
                TvShowsViewModel => ShellSection.TvShows,
                CollectionsViewModel or CollectionViewModel => ShellSection.Collections,
                BrowseViewModel or BrowseDetailViewModel => ShellSection.Browse,
                SettingsViewModel => ShellSection.Settings,
                _ => ShellSection.None,
            };
            GoBackCommand.NotifyCanExecuteChanged();
        };

        // Scanner events arrive on a background thread; a scan started from any page shows up here
        _scanner.ProgressChanged += (_, p) => OnUiThread(() => ShowScanProgress(p));
        _scanner.ScanCompleted += (_, s) => OnUiThread(() => _ = AfterScanAsync(s));
        _hideStatusTimer.Tick += (_, _) =>
        {
            _hideStatusTimer.Stop();
            IsScanStatusVisible = false;
            if (!IsScanning && _waitingNotices.TryDequeue(out var next)) ShowNotice(next);
        };

        // Short confirmations ("Added to Flight Queue") borrow the pill, unless a scan is using it
        WeakReferenceMessenger.Default.Register<ShellViewModel, NoticeMessage>(this, static (vm, msg) => vm.ShowNotice(msg.Text));
    }

    /// <summary>Browse is in the nav rail only when Radarr or Sonarr is set up.</summary>
    [ObservableProperty]
    private bool _isBrowseVisible;

    /// <summary>Windows thinks there is a network. Browse is greyed out without one (it needs TMDB).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BrowseToolTip))]
    private bool _isOnline;

    public string BrowseToolTip => IsOnline ? "Find movies and shows to download" : "Browse needs an internet connection";

    /// <summary>Called by Settings after Radarr or Sonarr is connected or removed.</summary>
    public void RefreshDownloads()
    {
        IsBrowseVisible = _downloads.AnyConfigured;
        if (!IsBrowseVisible && ActiveSection == ShellSection.Browse) _ = _navigation.NavigateRootAsync<HomeViewModel>();
    }

    private void ShowNotice(string text)
    {
        // A scan owns the pill; notices wait for it to finish (and for its result to be read) instead of being lost
        if (IsScanning || (_waitingNotices.Count > 0 && IsScanStatusVisible))
        {
            if (_waitingNotices.Count < 5) _waitingNotices.Enqueue(text);
            return;
        }
        ScanStatusText = text;
        IsScanStatusVisible = true;
        _hideStatusTimer.Stop();
        _hideStatusTimer.Start();
    }

    /// <summary>Shows the first page, then scans in the background if enabled. Called once the database is ready.</summary>
    public async Task StartAsync()
    {
        await _navigation.NavigateRootAsync<HomeViewModel>();
        if (_settings.Current.ScanOnStartup) _ = ScanInBackgroundAsync();
    }

    private async Task ScanInBackgroundAsync()
    {
        try
        {
            await _scanner.ScanAsync();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Library scan failed");
        }
    }

    private void ShowScanProgress(ScanProgress progress)
    {
        _hideStatusTimer.Stop();
        IsScanning = true;
        IsScanStatusVisible = true;
        ScanStatusText = progress.Total > 0
            ? $"{progress.Stage} · {progress.Done} of {progress.Total}"
            : $"{progress.Stage}…";
    }

    /// <summary>
    /// Runs on the UI thread after every scan: shows the new rows straight away, then fetches TMDB details for
    /// anything new (the pill keeps spinning), then shows the final result.
    /// </summary>
    private async Task AfterScanAsync(ScanSummary? scan)
    {
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());

        MetadataSummary? metadata = null;
        if (scan is not null)
        {
            try
            {
                // Created on the UI thread, so reports arrive here, queued ahead of this method's continuation
                var progress = new Progress<ScanProgress>(ShowScanProgress);
                metadata = await _metadata.ProcessPendingAsync(progress);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Fetching metadata failed");
            }

            if (metadata is { Matched: > 0 } or { NotFound: > 0 } or { EpisodesUpdated: > 0 })
                WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        }

        IsScanning = false;
        IsScanStatusVisible = true;
        ScanStatusText = DescribeScan(scan, metadata);
        _hideStatusTimer.Stop();
        _hideStatusTimer.Start();
    }

    /// <summary>
    /// Fetches details again for the whole library, optionally after deleting the image cache (the images come
    /// back with the details, so that needs TMDB too). Progress shows in the status pill.
    /// </summary>
    /// <returns>Null once it has run, or a message for the user saying why it couldn't start.</returns>
    public async Task<string?> RefreshAllMetadataAsync(bool clearImagesFirst)
    {
        if (IsScanning) return "A scan is running. Try again when it has finished.";

        IsScanning = true;   // claims the pill, and stops a second click starting another run
        ShowScanProgress(new ScanProgress("Connecting to TMDB", 0, 0, null));
        var connection = await _metadata.CheckConnectionAsync();
        if (connection != TmdbConnection.Connected)
        {
            IsScanning = false;
            IsScanStatusVisible = false;
            return ConnectionMessage(connection);
        }

        if (clearImagesFirst)
        {
            var freed = await Task.Run(_images.Clear);
            ImageLoader.ClearMemoryCache();
            _log.LogInformation("Cleared {Mb:0.0} MB of cached images before refreshing", freed / 1048576.0);
        }

        MetadataSummary? summary = null;
        try { summary = await _metadata.RefreshAllAsync(new Progress<ScanProgress>(ShowScanProgress)); }
        catch (Exception ex) { _log.LogError(ex, "Refreshing all metadata failed"); }
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());

        IsScanning = false;
        IsScanStatusVisible = true;
        ScanStatusText = summary is null ? "Details couldn't be refreshed" : DescribeRefresh(summary);
        _hideStatusTimer.Stop();
        _hideStatusTimer.Start();
        return null;
    }

    /// <summary>What to tell the user when TMDB can't be used.</summary>
    public static string ConnectionMessage(TmdbConnection connection) => connection switch
    {
        TmdbConnection.Connected => "Connected to TMDB.",
        TmdbConnection.NoKey => "There's no TMDB API key yet. Add one under Metadata.",
        TmdbConnection.KeyRejected => "TMDB didn't accept the API key. Check it under Metadata.",
        _ => "Couldn't reach TMDB. Check your internet connection.",
    };

    internal static string DescribeRefresh(MetadataSummary m)
    {
        var text = $"Refreshed {Count(m.Matched, "item")}";
        if (m.NotFound > 0) text += $" · {m.NotFound} not found on TMDB";
        if (m.Failed > 0) text += " · some details will be fetched later";
        return text;
    }

    internal static string DescribeScan(ScanSummary? s, MetadataSummary? m = null)
    {
        if (s is null) return "Scan didn't finish";

        var parts = new List<string>();
        if (s.MoviesAdded > 0) parts.Add(Count(s.MoviesAdded, "movie"));
        if (s.EpisodesAdded > 0) parts.Add(Count(s.EpisodesAdded, "episode"));
        var text = parts.Count > 0 ? "Added " + string.Join(", ", parts) : "Library up to date";

        if (s.UnavailableLibraries > 0) text += $" · {Count(s.UnavailableLibraries, "library", "libraries")} not connected";
        if (s.FailedLibraries > 0) text += " · some folders couldn't be read";

        if (m is not null)
        {
            if (m.NotFound > 0) text += $" · {m.NotFound} not found on TMDB";
            if (m.Failed > 0) text += " · some details will be fetched later";
        }
        return text;
    }

    internal static string Count(int n, string singular, string? plural = null) =>
        $"{n} {(n == 1 ? singular : plural ?? singular + "s")}";

    private static void OnUiThread(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    [RelayCommand]
    private Task GoHome() => _navigation.NavigateRootAsync<HomeViewModel>();

    [RelayCommand]
    private Task GoMovies() => _navigation.NavigateRootAsync<MoviesViewModel>();

    [RelayCommand]
    private Task GoTvShows() => _navigation.NavigateRootAsync<TvShowsViewModel>();

    [RelayCommand]
    private Task GoCollections() => _navigation.NavigateRootAsync<CollectionsViewModel>();

    [RelayCommand]
    private Task GoBrowse() => _navigation.NavigateRootAsync<BrowseViewModel>();

    [RelayCommand]
    private Task GoSettings() => _navigation.NavigateRootAsync<SettingsViewModel>();

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => _navigation.GoBack();

    private bool CanGoBack() => _navigation.CanGoBack;
}
