using CommunityToolkit.Mvvm.ComponentModel;

namespace Layover.App.Navigation;

/// <summary>
/// Page navigation by view model type. The shell shows <see cref="Current"/>, and a DataTemplate
/// in Views/ViewTemplates.xaml maps each page view model to its view.
/// </summary>
public interface INavigationService
{
    /// <summary>The page on screen.</summary>
    ObservableObject? Current { get; }

    /// <summary>The top level page the user is under (Home, Movies, TV Shows or Settings), for the nav rail highlight.</summary>
    ObservableObject? Root { get; }

    bool CanGoBack { get; }

    event EventHandler? Navigated;

    /// <summary>Opens a page on top of the current one (e.g. a detail page); Back returns.</summary>
    Task NavigateToAsync<TViewModel>(object? parameter = null) where TViewModel : ObservableObject;

    /// <summary>Switches to a top level page and clears the back history. Does nothing if already there.</summary>
    Task NavigateRootAsync<TViewModel>(object? parameter = null) where TViewModel : ObservableObject;

    void GoBack();
}

/// <summary>Implemented by page view models that load data when they are shown.</summary>
public interface INavigationAware
{
    Task OnNavigatedToAsync(object? parameter);
}
