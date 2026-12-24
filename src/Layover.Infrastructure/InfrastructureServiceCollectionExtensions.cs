using Layover.Core;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Downloads;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Metadata;
using Layover.Infrastructure.Playback;
using Layover.Infrastructure.Scanning;
using Layover.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <param name="databasePath">SQLite file to use; defaults to <see cref="AppPaths.Database"/>.</param>
    public static IServiceCollection AddLayoverInfrastructure(this IServiceCollection services, string? databasePath = null)
    {
        // A factory, not a scoped DbContext: the desktop app creates a short lived context per operation
        services.AddDbContextFactory<LayoverDbContext>(o =>
            o.UseSqlite($"Data Source={databasePath ?? AppPaths.Database}"));

        services.AddSingleton<ISettingsService>(_ => new JsonSettingsService());

        // One shared scanner, so a scan started anywhere is visible everywhere
        services.AddSingleton<ILibraryScanner, LibraryScanner>();
        services.AddSingleton<ILibraryFolderService, LibraryFolderService>();
        services.AddSingleton(sp => new LibraryWatcher(sp.GetRequiredService<ILibraryFolderService>(), sp.GetRequiredService<ILibraryScanner>(),
            sp.GetRequiredService<ISettingsService>(), sp.GetRequiredService<ILogger<LibraryWatcher>>()));
        services.AddSingleton<ILibraryReader, LibraryReader>();

        // TMDB metadata and the offline image cache
        services.AddHttpClient(ImageCache.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Layover/0.1");
        });
        services.AddSingleton<IImageCache, ImageCache>();
        services.AddSingleton<TmdbApi>();
        services.AddSingleton<ITmdbApi>(sp => sp.GetRequiredService<TmdbApi>());
        services.AddSingleton<ITmdbBrowseApi>(sp => sp.GetRequiredService<TmdbApi>());
        services.AddSingleton<IBrowseService, TmdbBrowseService>();
        services.AddSingleton<IMetadataService, TmdbMetadataService>();

        // Watch progress, and movie tech info (the app registers the IMediaProbe it needs)
        services.AddSingleton<IPlaybackStateService, PlaybackStateService>();
        services.AddSingleton<IMediaInfoService, MediaInfoService>();
        services.AddSingleton(_ => new TrickplayStore());

        // Collections and the Flight Queue
        services.AddSingleton<ICollectionService, CollectionService>();
        services.AddSingleton<IExtrasService, ExtrasService>();
        services.AddSingleton<IRenameService, RenameService>();
        services.AddSingleton<ILibraryDeleteService, LibraryDeleteService>();   // IRecycleBin comes from the app (Windows only)

        // Radarr and Sonarr on this PC. Short timeout: they are local, so a slow answer means they are not running.
        // No HttpClient logging, so request details never reach the log (the API key is a header, but be sure).
        services.AddHttpClient(DownloadService.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllLoggers();
        // Release searches go out to every indexer through Prowlarr and can take a while
        services.AddHttpClient(DownloadService.SearchHttpClientName, c => c.Timeout = TimeSpan.FromSeconds(90))
            .RemoveAllLoggers();
        services.AddSingleton<IDownloadService, DownloadService>();
        services.AddSingleton<IDownloadCheckStore>(sp => new DownloadCheckStore(sp.GetRequiredService<ILogger<DownloadCheckStore>>()));

        // Recommended rows on Browse
        services.AddSingleton<IRecommendationService>(sp => new RecommendationService(
            sp.GetRequiredService<ILibraryReader>(), sp.GetRequiredService<IDownloadService>(), sp.GetRequiredService<ITmdbApi>(),
            sp.GetRequiredService<ITmdbBrowseApi>(), sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<IDbContextFactory<LayoverDbContext>>(), sp.GetRequiredService<ILogger<RecommendationService>>()));
        return services;
    }
}
