using Layover.Core;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Metadata;
using Layover.Infrastructure.Playback;
using Layover.Infrastructure.Scanning;
using Layover.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        services.AddSingleton<ILibraryReader, LibraryReader>();

        // TMDB metadata and the offline image cache
        services.AddHttpClient(ImageCache.HttpClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Layover/0.1");
        });
        services.AddSingleton<IImageCache, ImageCache>();
        services.AddSingleton<ITmdbApi, TmdbApi>();
        services.AddSingleton<IMetadataService, TmdbMetadataService>();

        // Watch progress, and movie tech info (the app registers the IMediaProbe it needs)
        services.AddSingleton<IPlaybackStateService, PlaybackStateService>();
        services.AddSingleton<IMediaInfoService, MediaInfoService>();

        // Collections and the Flight Queue
        services.AddSingleton<ICollectionService, CollectionService>();
        return services;
    }
}
