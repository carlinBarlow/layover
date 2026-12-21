using Layover.Core;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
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

        // Registered in later phases as they are built:
        //   ILibraryScanner (6), IMetadataService + IImageCache (7), IPlaybackStateService (10)
        return services;
    }
}
