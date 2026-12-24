using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Layover.Infrastructure.Data;

public class LayoverDbContext(DbContextOptions<LayoverDbContext> options) : DbContext(options)
{
    public DbSet<LibraryFolder> LibraryFolders => Set<LibraryFolder>();
    public DbSet<Movie> Movies => Set<Movie>();
    public DbSet<Series> Series => Set<Series>();
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<Episode> Episodes => Set<Episode>();
    public DbSet<PlaybackState> PlaybackStates => Set<PlaybackState>();
    public DbSet<Collection> Collections => Set<Collection>();
    public DbSet<CollectionItem> CollectionItems => Set<CollectionItem>();
    public DbSet<HiddenRecommendation> HiddenRecommendations => Set<HiddenRecommendation>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // Enums as text ("Movies", "Pending") so the database is readable in DB Browser
        b.Properties<LibraryKind>().HaveConversion<string>();
        b.Properties<MediaKind>().HaveConversion<string>();
        b.Properties<MetadataStatus>().HaveConversion<string>();
        b.Properties<LibraryItemKind>().HaveConversion<string>();
        b.Properties<BrowseKind>().HaveConversion<string>();

        // SQLite has no time zone, so DateTimes come back as Unspecified; every DateTime here is UTC
        b.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Windows paths are case insensitive, so comparisons and unique indexes on paths are too
        b.Entity<LibraryFolder>(e =>
        {
            e.Property(x => x.Path).UseCollation("NOCASE");
            e.HasIndex(x => x.Path).IsUnique();
        });

        b.Entity<Movie>(e =>
        {
            e.Property(x => x.FilePath).UseCollation("NOCASE");
            e.HasIndex(x => x.FilePath).IsUnique();
            e.HasIndex(x => x.DateAddedUtc);       // Recently Added
            e.HasIndex(x => x.MetadataStatus);     // pending lookups
        });

        b.Entity<Series>(e =>
        {
            e.Property(x => x.FolderPath).UseCollation("NOCASE");
            e.HasIndex(x => x.FolderPath).IsUnique();
            e.HasIndex(x => x.MetadataStatus);
        });

        b.Entity<Season>(e =>
        {
            e.HasIndex(x => new { x.SeriesId, x.SeasonNumber }).IsUnique();
        });

        b.Entity<Episode>(e =>
        {
            e.Property(x => x.FilePath).UseCollation("NOCASE");
            e.HasIndex(x => x.FilePath).IsUnique();
            e.HasIndex(x => new { x.SeriesId, x.SeasonNumber, x.EpisodeNumber });
            e.HasIndex(x => x.DateAddedUtc);       // Recently Added Episodes

            // SeriesId is a shortcut past the season (no navigation property); deleting a series removes its episodes
            e.HasOne<Series>().WithMany().HasForeignKey(x => x.SeriesId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PlaybackState>(e =>
        {
            e.HasIndex(x => new { x.Kind, x.MediaId }).IsUnique();
            e.HasIndex(x => x.LastPlayedUtc);      // Continue Watching
        });

        b.Entity<Collection>(e =>
        {
            e.Property(x => x.Name).UseCollation("NOCASE");
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CollectionItem>(e =>
        {
            e.HasIndex(x => new { x.CollectionId, x.Kind, x.MediaId }).IsUnique();
            e.HasIndex(x => new { x.Kind, x.MediaId });   // watched items leaving the Flight Queue
        });

        b.Entity<HiddenRecommendation>(e =>
        {
            e.HasIndex(x => new { x.Kind, x.TmdbId }).IsUnique();
        });
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}
