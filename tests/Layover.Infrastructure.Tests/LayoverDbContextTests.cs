using Layover.Core.Models;
using Layover.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Layover.Infrastructure.Tests;

public sealed class LayoverDbContextTests : IAsyncLifetime
{
    private TestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();
    public Task DisposeAsync() { _db.Dispose(); return Task.CompletedTask; }

    [Fact]
    public async Task Model_has_no_changes_missing_from_migrations()
    {
        // Fails when an entity changes without "dotnet ef migrations add"
        await using var ctx = _db.CreateDbContext();
        Assert.False(ctx.Database.HasPendingModelChanges());
        Assert.Empty(await ctx.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Saves_and_loads_a_full_series()
    {
        await using (var ctx = _db.CreateDbContext())
        {
            var series = await SaveSeriesAsync(ctx, "Breaking Bad");
            var season = new Season { Series = series, SeasonNumber = 1 };
            season.Episodes.Add(NewEpisode(series, 1, 1, @"D:\TV\Breaking Bad (2008)\Season 01\Breaking Bad S01E01.mkv",
                airDate: new DateOnly(2008, 1, 20)));
            ctx.Seasons.Add(season);
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = _db.CreateDbContext())
        {
            var loaded = await ctx.Series.Include(s => s.Seasons).ThenInclude(s => s.Episodes).SingleAsync();
            var episode = loaded.Seasons.Single().Episodes.Single();

            Assert.Equal("Breaking Bad", loaded.Title);
            Assert.Equal(new DateOnly(2008, 1, 20), episode.AirDate);
            Assert.Equal(loaded.Id, episode.SeriesId);
        }
    }

    [Fact]
    public async Task Movie_file_path_is_unique_ignoring_case()
    {
        await using var ctx = _db.CreateDbContext();
        var folder = NewFolder(ctx, @"D:\Movies");
        ctx.Movies.Add(NewMovie(folder, @"D:\Movies\Heat (1995)\Heat (1995).mkv"));
        await ctx.SaveChangesAsync();

        ctx.Movies.Add(NewMovie(folder, @"d:\movies\heat (1995)\HEAT (1995).MKV"));

        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Path_lookups_ignore_case()
    {
        await using (var ctx = _db.CreateDbContext())
        {
            var folder = NewFolder(ctx, @"D:\Movies");
            ctx.Movies.Add(NewMovie(folder, @"D:\Movies\Heat (1995)\Heat (1995).mkv"));
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = _db.CreateDbContext())
        {
            Assert.True(await ctx.Movies.AnyAsync(m => m.FilePath == @"d:\MOVIES\heat (1995)\heat (1995).mkv"));
        }
    }

    [Fact]
    public async Task Season_number_is_unique_per_series()
    {
        await using var ctx = _db.CreateDbContext();
        var series = await SaveSeriesAsync(ctx, "Show");
        ctx.Seasons.Add(new Season { Series = series, SeasonNumber = 1 });
        ctx.Seasons.Add(new Season { Series = series, SeasonNumber = 1 });

        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Playback_state_is_unique_per_item()
    {
        await using var ctx = _db.CreateDbContext();
        ctx.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Movie, MediaId = 1 });
        ctx.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Episode, MediaId = 1 });   // different kind is fine
        await ctx.SaveChangesAsync();

        ctx.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Movie, MediaId = 1 });

        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_a_series_removes_its_seasons_and_episodes()
    {
        await using (var ctx = _db.CreateDbContext())
        {
            var series = await SaveSeriesAsync(ctx, "Show");
            var season = new Season { Series = series, SeasonNumber = 1 };
            season.Episodes.Add(NewEpisode(series, 1, 1, @"D:\TV\Show\Season 01\Show S01E01.mkv"));
            season.Episodes.Add(NewEpisode(series, 1, 2, @"D:\TV\Show\Season 01\Show S01E02.mkv"));
            ctx.Seasons.Add(season);
            await ctx.SaveChangesAsync();
        }

        // Delete in the database (no tracked children) so the FK cascade itself is tested
        await using (var ctx = _db.CreateDbContext())
            await ctx.Series.ExecuteDeleteAsync();

        await using (var ctx = _db.CreateDbContext())
        {
            Assert.Equal(0, await ctx.Seasons.CountAsync());
            Assert.Equal(0, await ctx.Episodes.CountAsync());
        }
    }

    [Fact]
    public async Task Removing_a_library_folder_removes_its_movies()
    {
        await using (var ctx = _db.CreateDbContext())
        {
            var folder = NewFolder(ctx, @"D:\Movies");
            ctx.Movies.Add(NewMovie(folder, @"D:\Movies\A (2001)\A (2001).mkv"));
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = _db.CreateDbContext())
            await ctx.LibraryFolders.ExecuteDeleteAsync();

        await using (var ctx = _db.CreateDbContext())
            Assert.Equal(0, await ctx.Movies.CountAsync());
    }

    [Fact]
    public async Task Enums_are_stored_as_text()
    {
        await using var ctx = _db.CreateDbContext();
        NewFolder(ctx, @"D:\TV", LibraryKind.TvShows);
        await ctx.SaveChangesAsync();

        var stored = await ctx.Database.SqlQueryRaw<string>("SELECT Kind AS Value FROM LibraryFolders").SingleAsync();

        Assert.Equal("TvShows", stored);
    }

    [Fact]
    public async Task DateTimes_come_back_as_utc()
    {
        var added = new DateTime(2026, 12, 21, 18, 30, 0, DateTimeKind.Utc);
        await using (var ctx = _db.CreateDbContext())
        {
            var folder = NewFolder(ctx, @"D:\Movies");
            folder.LastScannedUtc = added;
            var movie = NewMovie(folder, @"D:\Movies\A (2001)\A (2001).mkv");
            movie.DateAddedUtc = added;
            ctx.Movies.Add(movie);
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = _db.CreateDbContext())
        {
            var movie = await ctx.Movies.Include(m => m.LibraryFolder).SingleAsync();
            Assert.Equal(DateTimeKind.Utc, movie.DateAddedUtc.Kind);
            Assert.Equal(added, movie.DateAddedUtc);
            Assert.Equal(DateTimeKind.Utc, movie.LibraryFolder.LastScannedUtc!.Value.Kind);   // nullable too
        }
    }

    [Fact]
    public async Task Computed_progress_is_not_stored()
    {
        await using var ctx = _db.CreateDbContext();
        var columns = await ctx.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('PlaybackStates')").ToListAsync();

        Assert.Contains("PositionMs", columns);
        Assert.DoesNotContain("Progress", columns);
    }

    // ---- helpers ----

    private static LibraryFolder NewFolder(LayoverDbContext ctx, string path, LibraryKind kind = LibraryKind.Movies)
    {
        var folder = new LibraryFolder { Path = path, Kind = kind };
        ctx.LibraryFolders.Add(folder);
        return folder;
    }

    private static Movie NewMovie(LibraryFolder folder, string path) =>
        new() { LibraryFolder = folder, FilePath = path, Title = Path.GetFileNameWithoutExtension(path) };

    /// <summary>Saved first so its Id exists: Episode.SeriesId has no navigation for EF to fix up.</summary>
    private static async Task<Series> SaveSeriesAsync(LayoverDbContext ctx, string title)
    {
        var series = new Series
        {
            LibraryFolder = NewFolder(ctx, $@"D:\TV {Guid.NewGuid():N}", LibraryKind.TvShows),
            FolderPath = $@"D:\TV\{title}",
            Title = title,
        };
        ctx.Series.Add(series);
        await ctx.SaveChangesAsync();
        return series;
    }

    private static Episode NewEpisode(Series series, int season, int episode, string path, DateOnly? airDate = null) =>
        new() { SeriesId = series.Id, SeasonNumber = season, EpisodeNumber = episode, FilePath = path, AirDate = airDate };
}

/// <summary>Checks against a real database file, which is what the app uses.</summary>
public sealed class LayoverDatabaseFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "LayoverTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();   // release the file so it can be deleted
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task Initialize_creates_the_file_and_turns_on_wal()
    {
        Directory.CreateDirectory(_dir);
        var dbPath = Path.Combine(_dir, "library.db");

        var services = new ServiceCollection().AddLayoverInfrastructure(dbPath).BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<LayoverDbContext>>();

        await LayoverDatabase.InitializeAsync(factory);
        await LayoverDatabase.InitializeAsync(factory);   // safe to run on every startup

        await using var ctx = await factory.CreateDbContextAsync();
        var connection = ctx.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        var mode = (string?)await command.ExecuteScalarAsync();

        Assert.True(File.Exists(dbPath));
        Assert.Equal("wal", mode);
    }
}
