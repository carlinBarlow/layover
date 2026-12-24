using Layover.App.Navigation;
using Layover.App.Playback;
using Layover.App.Services;
using Layover.App.ViewModels;
using Layover.App.Views;
using Layover.Core.Services;
using LibVLCSharp.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Layover.App;

public static class AppServiceCollectionExtensions
{
    public static IServiceCollection AddLayoverApp(this IServiceCollection services)
    {
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<DriveMonitor>();
        services.AddSingleton<IRecycleBin, Interop.RecycleBin>();
        services.AddSingleton<LibraryActions>();
        services.AddSingleton<TrickplayGenerator>();
        services.AddSingleton<TrickplayService>();
        services.AddSingleton<GamepadService>();
        services.AddSingleton<DownloadMonitor>();
        services.AddSingleton<SearchViewModel>();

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
        services.AddTransient<CollectionsViewModel>();
        services.AddTransient<CollectionViewModel>();
        services.AddTransient<BrowseViewModel>();
        services.AddTransient<BrowseDetailViewModel>();

        // One LibVLC for the whole app. Creating it loads the plugins (slow the first time), so it is lazy
        // and App warms it up in the background after startup.
        services.AddSingleton(_ => new Lazy<LibVLC>(() =>
        {
            LibVLCSharp.Shared.Core.Initialize();
            // Our own matcher picks the sidecar subtitles; VLC's fuzzy one would add duplicates and strays
            return new LibVLC("--no-video-title-show", "--no-sub-autodetect-file");
        }));
        services.AddSingleton<IMediaProbe, LibVlcMediaProbe>();
        services.AddSingleton<IPlaybackPreparer, PlaybackPreparer>();
        services.AddSingleton<IPlaybackLauncher, PlaybackLauncher>();
        services.AddTransient<PlayerViewModel>();
        return services;
    }
}
