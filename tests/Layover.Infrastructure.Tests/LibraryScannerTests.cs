using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class LibraryScannerTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private TestDatabase _db = null!;
    private LibraryScanner _scanner = null!;
    private LibraryFolderService _folders = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _scanner = new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance);
        _folders = new LibraryFolderService(_db);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- Movies

    [Fact]
    public async Task Finds_movies_and_parses_titles()
    {
        _disk.Create(
            @"Movies\Inception (2010)\Inception (2010).mkv",
            @"Movies\The Matrix (1999) [tmdbid-603]\The Matrix (1999).mp4",
            @"Movies\Tears.of.Steel.2012.720p.WEB.x264.mov",        // loose file in the root
            @"Movies\Heat\Heat.1995.1080p.BluRay.x264.mkv");         // folder has no year, file does
        await AddLibrary("Movies", LibraryKind.Movies);

        var summary = await _scanner.ScanAsync();

        Assert.Equal(4, summary!.MoviesAdded);
        var movies = await Query(db => db.Movies.OrderBy(m => m.SortTitle).ToListAsync());
        Assert.Equal(["Heat", "Inception", "The Matrix", "Tears of Steel"], movies.Select(m => m.Title));
        Assert.Equal([1995, 2010, 1999, 2012], movies.Select(m => m.Year ?? 0));
        Assert.Equal(603, movies.Single(m => m.Title == "The Matrix").TmdbId);
        Assert.Equal("Matrix", movies.Single(m => m.Title == "The Matrix").SortTitle);
        Assert.All(movies, m => Assert.Equal(MetadataStatus.Pending, m.MetadataStatus));
    }

    [Fact]
    public async Task Skips_samples_extras_and_non_videos()
    {
        _disk.Create(
            @"Movies\Movie (2010)\Movie (2010).mkv",
            @"Movies\Movie (2010)\movie-sample.mkv",                 // small sample file
            @"Movies\Movie (2010)\Extras\Making Of.mkv",             // extras folder
            @"Movies\Movie (2010)\Featurettes\Interview.mp4",
            @"Movies\Movie (2010)\Trailers\Teaser.mp4",
            @"Movies\Movie (2010)\Movie (2010)-trailer.mkv",          // suffixed extra next to the movie
            @"Movies\Movie (2010)\Movie (2010) - behindthescenes.mkv",
            @"Movies\Movie (2010)\Movie (2010).en.srt",
            @"Movies\Movie (2010)\poster.jpg",
            @"Movies\Movie (2010)\notes.txt",
            @"Movies\.hidden\Secret (2000).mkv");                   // dot folder
        await AddLibrary("Movies", LibraryKind.Movies);

        var summary = await _scanner.ScanAsync();

        Assert.Equal(1, summary!.MoviesAdded);
    }

    [Fact]
    public async Task Folder_with_several_movies_uses_file_names()
    {
        _disk.Create(
            @"Movies\Collection\Alien.1979.mkv",
            @"Movies\Collection\Aliens.1986.mkv");
        await AddLibrary("Movies", LibraryKind.Movies);

        await _scanner.ScanAsync();

        var titles = await Query(db => db.Movies.OrderBy(m => m.Title).Select(m => m.Title).ToListAsync());
        Assert.Equal(["Alien", "Aliens"], titles);
    }

    [Fact]
    public async Task Rescan_without_changes_changes_nothing()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv", @"Movies\B (2002)\B (2002).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);
        await _scanner.ScanAsync();

        var second = await _scanner.ScanAsync();

        Assert.False(second!.HasChanges);
        Assert.Equal(2, await Query(db => db.Movies.CountAsync()));
    }

    [Fact]
    public async Task Changed_file_counts_as_updated()
    {
        var file = _disk.Create(@"Movies\A (2001)\A (2001).mkv")[0];
        await AddLibrary("Movies", LibraryKind.Movies);
        await _scanner.ScanAsync();

        File.WriteAllBytes(file, new byte[100]);
        var second = await _scanner.ScanAsync();

        Assert.Equal(1, second!.Updated);
        Assert.Equal(100, await Query(db => db.Movies.Select(m => m.FileSize).SingleAsync()));
    }

    [Fact]
    public async Task Deleted_file_is_flagged_missing_and_comes_back_with_same_id()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv", @"Movies\B (2002)\B (2002).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);
        await _scanner.ScanAsync();
        var idBefore = await Query(db => db.Movies.Where(m => m.Title == "B").Select(m => m.Id).SingleAsync());

        _disk.Delete(@"Movies\B (2002)");
        var afterDelete = await _scanner.ScanAsync();

        Assert.Equal(1, afterDelete!.Missing);
        Assert.True(await Query(db => db.Movies.Where(m => m.Title == "B").Select(m => m.IsMissing).SingleAsync()));

        _disk.Create(@"Movies\B (2002)\B (2002).mkv");
        var afterRestore = await _scanner.ScanAsync();

        Assert.Equal(1, afterRestore!.Updated);
        var restored = await Query(db => db.Movies.SingleAsync(m => m.Title == "B"));
        Assert.False(restored.IsMissing);
        Assert.Equal(idBefore, restored.Id);   // same row, so watch progress survives
    }

    [Fact]
    public async Task Missing_library_folder_is_unavailable_and_nothing_is_flagged_missing()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);
        await _scanner.ScanAsync();

        _disk.Delete("Movies");   // like unplugging the drive
        var summary = await _scanner.ScanAsync();

        Assert.Equal(1, summary!.UnavailableLibraries);
        Assert.Equal(0, summary.Missing);
        Assert.False(await Query(db => db.Movies.Select(m => m.IsMissing).SingleAsync()));
        Assert.False(await Query(db => db.LibraryFolders.Select(f => f.IsAvailable).SingleAsync()));
    }

    [Fact]
    public async Task Scan_records_last_scanned_time()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);

        await _scanner.ScanAsync();

        var folder = (await _folders.GetAllAsync()).Single();
        Assert.NotNull(folder.LastScannedUtc);
        Assert.True(folder.IsAvailable);
        Assert.Equal(1, folder.ItemCount);
    }

    // ---------------------------------------------------------------- TV

    [Fact]
    public async Task Finds_shows_seasons_and_episodes()
    {
        _disk.Create(
            @"TV\Breaking Bad (2008)\Season 01\Breaking Bad S01E01.mkv",
            @"TV\Breaking Bad (2008)\Season 01\Breaking Bad S01E02.mkv",
            @"TV\Breaking Bad (2008)\Season 02\Breaking Bad S02E01.mkv",
            @"TV\Planet Earth (2006) [tmdbid-1044]\Specials\Planet Earth S00E01.mkv",
            @"TV\Planet Earth (2006) [tmdbid-1044]\Season 01\Planet Earth S01E01-E02.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);

        var summary = await _scanner.ScanAsync();

        Assert.Equal(5, summary!.EpisodesAdded);
        var series = await Query(db => db.Series.Include(s => s.Seasons).ThenInclude(s => s.Episodes).OrderBy(s => s.Title).ToListAsync());
        Assert.Equal(["Breaking Bad", "Planet Earth"], series.Select(s => s.Title));
        Assert.Equal([1, 2], series[0].Seasons.Select(s => s.SeasonNumber).Order());
        Assert.Equal(1044, series[1].TmdbId);
        Assert.Equal([0, 1], series[1].Seasons.Select(s => s.SeasonNumber).Order());

        var multi = series[1].Seasons.Single(s => s.SeasonNumber == 1).Episodes.Single();
        Assert.Equal((1, 2), (multi.EpisodeNumber, multi.EpisodeNumberEnd!.Value));
        Assert.All(series.SelectMany(s => s.Seasons).SelectMany(s => s.Episodes), e => Assert.Equal(e.Season.SeriesId, e.SeriesId));
    }

    [Fact]
    public async Task Episodes_without_a_season_folder_use_the_file_name()
    {
        _disk.Create(
            @"TV\Show (2020)\Show S02E03.mkv",
            @"TV\Show (2020)\Show S02E04.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);

        await _scanner.ScanAsync();

        var seasons = await Query(db => db.Seasons.Select(s => s.SeasonNumber).ToListAsync());
        Assert.Equal([2], seasons);
    }

    [Fact]
    public async Task Files_without_episode_numbers_are_skipped_and_counted()
    {
        _disk.Create(
            @"TV\Show (2020)\Season 01\Show S01E01.mkv",
            @"TV\Show (2020)\Season 01\Behind the camera.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);

        var summary = await _scanner.ScanAsync();

        Assert.Equal(1, summary!.EpisodesAdded);
        Assert.Equal(1, summary.Unparsed);
    }

    [Fact]
    public async Task Show_folder_without_videos_is_not_a_show()
    {
        _disk.Create(@"TV\Empty Show (2020)\poster.jpg");
        await AddLibrary("TV", LibraryKind.TvShows);

        await _scanner.ScanAsync();

        Assert.Equal(0, await Query(db => db.Series.CountAsync()));
    }

    [Fact]
    public async Task New_episode_joins_existing_show_and_season()
    {
        _disk.Create(@"TV\Show (2020)\Season 01\Show S01E01.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);
        await _scanner.ScanAsync();

        _disk.Create(@"TV\Show (2020)\Season 01\Show S01E02.mkv", @"TV\Show (2020)\Season 02\Show S02E01.mkv");
        var second = await _scanner.ScanAsync();

        Assert.Equal(2, second!.EpisodesAdded);
        Assert.Equal(1, await Query(db => db.Series.CountAsync()));
        Assert.Equal(2, await Query(db => db.Seasons.CountAsync()));
    }

    [Fact]
    public async Task Deleted_show_folder_flags_show_and_episodes_missing()
    {
        _disk.Create(@"TV\A (2020)\Season 01\A S01E01.mkv", @"TV\B (2021)\Season 01\B S01E01.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);
        await _scanner.ScanAsync();

        _disk.Delete(@"TV\B (2021)");
        var summary = await _scanner.ScanAsync();

        Assert.Equal(1, summary!.Missing);
        Assert.True(await Query(db => db.Series.Where(s => s.Title == "B").Select(s => s.IsMissing).SingleAsync()));
        Assert.False(await Query(db => db.Series.Where(s => s.Title == "A").Select(s => s.IsMissing).SingleAsync()));
    }

    [Fact]
    public async Task Tv_library_counts_shows_and_episodes()
    {
        _disk.Create(@"TV\A (2020)\Season 01\A S01E01.mkv", @"TV\A (2020)\Season 01\A S01E02.mkv");
        await AddLibrary("TV", LibraryKind.TvShows);

        await _scanner.ScanAsync();

        var folder = (await _folders.GetAllAsync()).Single();
        Assert.Equal((1, 2), (folder.ItemCount, folder.EpisodeCount));
    }

    // ---------------------------------------------------------------- Scanner behaviour

    [Fact]
    public async Task Second_scan_while_one_is_running_returns_null()
    {
        for (var i = 0; i < 300; i++) _disk.Create($@"Movies\M{i} (2000)\M{i} (2000).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);

        var first = _scanner.ScanAsync();
        var second = await _scanner.ScanAsync();

        Assert.Null(second);
        Assert.NotNull(await first);
        Assert.False(_scanner.IsScanning);
    }

    [Fact]
    public async Task Raises_progress_and_completed_events()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv");
        await AddLibrary("Movies", LibraryKind.Movies);
        var stages = new List<string>();
        ScanSummary? completed = null;
        _scanner.ProgressChanged += (_, p) => { lock (stages) stages.Add(p.Stage); };
        _scanner.ScanCompleted += (_, s) => completed = s;

        await _scanner.ScanAsync();

        Assert.Contains("Scanning Movies", stages);
        Assert.NotNull(completed);
        Assert.Equal(1, completed.MoviesAdded);
    }

    [Fact]
    public async Task Scans_several_libraries()
    {
        _disk.Create(@"Movies\A (2001)\A (2001).mkv", @"TV\Show (2020)\Season 01\Show S01E01.mkv");
        await AddLibrary("Movies", LibraryKind.Movies);
        await AddLibrary("TV", LibraryKind.TvShows);

        var summary = await _scanner.ScanAsync();

        Assert.Equal((1, 1), (summary!.MoviesAdded, summary.EpisodesAdded));
    }

    // ---------------------------------------------------------------- helpers

    private Task AddLibrary(string relative, LibraryKind kind)
    {
        Directory.CreateDirectory(_disk.PathOf(relative));
        return _folders.AddAsync(_disk.PathOf(relative), kind);
    }

    private async Task<T> Query<T>(Func<LayoverDbContext, Task<T>> query)
    {
        await using var ctx = _db.CreateDbContext();
        return await query(ctx);
    }
}
