using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Data;

public static class LayoverDatabase
{
    /// <summary>Creates or upgrades the database to the latest migration. Call once at startup.</summary>
    public static async Task InitializeAsync(IDbContextFactory<LayoverDbContext> factory, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.MigrateAsync(ct);

        // WAL lets pages read while the scanner writes. The mode is saved in the database file.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }
}
