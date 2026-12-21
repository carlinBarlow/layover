using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.App.Navigation;

namespace Layover.App.ViewModels;

public enum ShellSection { None, Home, Movies, TvShows, Settings }

/// <summary>The main window: nav rail, the page on screen and back navigation.</summary>
public partial class ShellViewModel : ObservableObject
{
    private readonly INavigationService _navigation;

    [ObservableProperty]
    private ObservableObject? _currentPage;

    [ObservableProperty]
    private ShellSection _activeSection;

    public ShellViewModel(INavigationService navigation)
    {
        _navigation = navigation;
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
    }

    /// <summary>Shows the first page. Called once the database is ready.</summary>
    public Task StartAsync() => _navigation.NavigateRootAsync<HomeViewModel>();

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
