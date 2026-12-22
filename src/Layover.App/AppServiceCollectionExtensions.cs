using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels;
using Layover.App.Views;
using Microsoft.Extensions.DependencyInjection;

namespace Layover.App;

public static class AppServiceCollectionExtensions
{
    public static IServiceCollection AddLayoverApp(this IServiceCollection services)
    {
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();

        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellWindow>();

        // Pages are transient: each visit gets a fresh view model that loads current data
        services.AddTransient<HomeViewModel>();
        services.AddTransient<MoviesViewModel>();
        services.AddTransient<TvShowsViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<MovieDetailViewModel>();
        services.AddTransient<SeriesDetailViewModel>();
        services.AddTransient<FixMatchViewModel>();

        // LibVLC and the player are registered in Phase 9
        return services;
    }
}
