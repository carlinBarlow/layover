using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

public enum ShellSection { None, Home, Movies, TvShows, Settings }

/// <summary>The main window: nav rail, the page on screen, back navigation and the scan status pill.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settings;
    private readonly ILogger<ShellViewModel> _log;
    private readonly DispatcherTimer _hideStatusTimer = new() { Interval = TimeSpan.FromSeconds(4) };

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

    public ShellViewModel(INavigationService navigation, ILibraryScanner scanner, ISettingsService settings, ILogger<ShellViewModel> log)
    {
        _navigation = navigation;
        _scanner = scanner;
        _settings = settings;
        _log = log;

        _navigation.Navigated += (_, _) =>
        {
            CurrentPage = _navigation.Current;
            ActiveSection = _navigation.Root switch
            {
                HomeViewModel => ShellSection.Home,
                MoviesViewModel => ShellSection.Movies,
                TvShowsViewModel => ShellSection.TvShows,
                SettingsViewModel => ShellSection.Settings,
                _ => ShellSection.None,
            };
            GoBackCommand.NotifyCanExecuteChanged();
        };

        // Scanner events arrive on a background thread; a scan started from any page shows up here
        _scanner.ProgressChanged += (_, p) => OnUiThread(() => ShowScanProgress(p));
        _scanner.ScanCompleted += (_, s) => OnUiThread(() => ShowScanCompleted(s));
        _hideStatusTimer.Tick += (_, _) => { _hideStatusTimer.Stop(); IsScanStatusVisible = false; };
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

    private void ShowScanCompleted(ScanSummary? summary)
    {
        IsScanning = false;
        IsScanStatusVisible = true;
        ScanStatusText = DescribeScan(summary);
        _hideStatusTimer.Stop();
        _hideStatusTimer.Start();

        WeakReferenceMessenger.Default.Send(new LibraryScanCompletedMessage(summary));
    }

    internal static string DescribeScan(ScanSummary? s)
    {
        if (s is null) return "Scan didn't finish";

        var parts = new List<string>();
        if (s.MoviesAdded > 0) parts.Add(Count(s.MoviesAdded, "movie"));
        if (s.EpisodesAdded > 0) parts.Add(Count(s.EpisodesAdded, "episode"));
        var text = parts.Count > 0 ? "Added " + string.Join(", ", parts) : "Library up to date";

        if (s.UnavailableLibraries > 0) text += $" · {Count(s.UnavailableLibraries, "library", "libraries")} not connected";
        if (s.FailedLibraries > 0) text += " · some folders couldn't be read";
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
    private Task GoSettings() => _navigation.NavigateRootAsync<SettingsViewModel>();

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => _navigation.GoBack();

    private bool CanGoBack() => _navigation.CanGoBack;
}
