using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Layover.App.Navigation;

public sealed class NavigationService(IServiceProvider services, ILogger<NavigationService> log) : INavigationService
{
    private readonly Stack<ObservableObject> _back = new();

    public ObservableObject? Current { get; private set; }
    public ObservableObject? Root => _back.Count > 0 ? _back.Last() : Current;   // Stack enumerates top first
    public bool CanGoBack => _back.Count > 0;

    public event EventHandler? Navigated;

    public Task NavigateToAsync<T>(object? parameter = null) where T : ObservableObject
    {
        if (Current is not null) _back.Push(Current);
        return ShowAsync(services.GetRequiredService<T>(), parameter);
    }

    public Task NavigateRootAsync<T>(object? parameter = null) where T : ObservableObject
    {
        if (Current is T && _back.Count == 0) return Task.CompletedTask;
        _back.Clear();
        return ShowAsync(services.GetRequiredService<T>(), parameter);
    }

    public void GoBack()
    {
        if (_back.Count == 0) return;
        Current = _back.Pop();
        Navigated?.Invoke(this, EventArgs.Empty);
    }

    private async Task ShowAsync(ObservableObject page, object? parameter)
    {
        // Show the page first so navigation feels instant, then let it load its data
        Current = page;
        Navigated?.Invoke(this, EventArgs.Empty);

        if (page is not INavigationAware aware) return;
        try
        {
            await aware.OnNavigatedToAsync(parameter);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Loading page {Page} failed", page.GetType().Name);
        }
    }
}
