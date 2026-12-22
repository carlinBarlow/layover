using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Metadata;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

/// <summary>Real scanner and database, fake TMDB and image downloads.</summary>
public sealed class TmdbMetadataServiceTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private readonly FakeTmdbApi _tmdb = new();
    private readonly FakeImageCache _images = new();
    private TestDatabase _db = null!;
    private LibraryScanner _scanner = null!;
    private TmdbMetadataService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _scanner = new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance);
        // One at a time: the in memory test database shares a single connection
        _service = new TmdbMetadataService(_db, _tmdb, _images, NullLogger<TmdbMetadataService>.Instance, maxConcurrency: 1);

        _tmdb.Movies.Add(new(45745, "Sintel", null, 2010, "A girl searches for a dragon.", "/sintel.jpg"));
        _tmdb.MovieDetails[45745] = new(45745, "Sintel", null, 2010, "A lonely girl searches for her dragon.", "Not every friend is forever.",
                                        15, ["Animation", "Fantasy"], 7.1, "PG", "/sintel.jpg", "/sintel-bg.jpg");
        _tmdb.Shows.Add(new(1396, "Breaking Bad", null, 2008, null, "/bb.jpg"));
        _tmdb.ShowDetails[1396] = new(1396, "Breaking Bad", 2008, "A teacher turns to crime.", ["Drama", "Crime"], 8.9, "TV-MA", "/bb.jpg", "/bb-bg.jpg");
        _tmdb.Seasons[(1396, 1)] = new(1, "Season 1", "The first season.", "/bb-s1.jpg",
        [
            new(1, "Pilot", "Walter is diagnosed.", new DateOnly(2008, 1, 20), 58, "/e1.jpg"),
            new(2, "Cat's in the Bag...", "Cleanup.", new DateOnly(2008, 1, 27), 48, "/e2.jpg"),
            new(3, "...And the Bag's in the River", null, new DateOnly(2008, 2, 10), 48, null),
        ]);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- movies

    [Fact]
    public async Task Matches_a_movie_and_fills_details_and_images()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal((1, 0, 0), (summary!.Matched, summary.NotFound, summary.Failed));
        var movie = await Single<Movie>();
        Assert.Equal(MetadataStatus.Matched, movie.MetadataStatus);
        Assert.Equal(45745, movie.TmdbId);
        Assert.Equal("A lonely girl searches for her dragon.", movie.Overview);
        Assert.Equal("Not every friend is forever.", movie.Tagline);
        Assert.Equal(15, movie.RuntimeMinutes);
        Assert.Equal("Animation, Fantasy", movie.Genres);
        Assert.Equal(7.1, movie.CommunityRating);
        Assert.Equal("PG", movie.ContentRating);
        Assert.Equal(@"C:\cache\movie\45745\poster.jpg", movie.PosterPath);
        Assert.Equal(@"C:\cache\movie\45745\backdrop.jpg", movie.BackdropPath);
        Assert.Equal(["movie/45745/poster w342", "movie/45745/backdrop w1280"], _images.Downloads);
    }

    [Fact]
    public async Task Tmdb_id_in_the_folder_name_skips_the_search()
    {
        await ScanMovies(@"Some Odd Name (1999) [tmdbid-45745]\movie.mkv");

        await _service.ProcessPendingAsync();

        Assert.DoesNotContain(_tmdb.Calls, c => c.StartsWith("search"));
        var movie = await Single<Movie>();
        Assert.Equal("Sintel", movie.Title);   // TMDB's title replaces the folder's
        Assert.Equal(MetadataStatus.Matched, movie.MetadataStatus);
    }

    [Fact]
    public async Task Retries_the_search_without_the_year()
    {
        // The file says 2009; TMDB has it as 2010, so the strict year search finds nothing
        await ScanMovies(@"Sintel (2009)\Sintel (2009).mkv");

        await _service.ProcessPendingAsync();

        Assert.Equal(["search-movie Sintel 2009", "search-movie Sintel"], _tmdb.Calls.Where(c => c.StartsWith("search")));
        Assert.Equal(MetadataStatus.Matched, (await Single<Movie>()).MetadataStatus);
    }

    [Fact]
    public async Task Unknown_movie_is_marked_not_found_and_not_retried()
    {
        await ScanMovies(@"Home Video (2015)\Home Video (2015).mkv");

        var first = await _service.ProcessPendingAsync();
        var second = await _service.ProcessPendingAsync();

        Assert.Equal(1, first!.NotFound);
        Assert.Equal(MetadataStatus.NotFound, (await Single<Movie>()).MetadataStatus);
        Assert.Equal(0, second!.NotFound);   // nothing left to do
    }

    [Fact]
    public async Task Failed_image_download_leaves_the_movie_pending()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        _images.Fail = true;

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal(1, summary!.Failed);
        var movie = await Single<Movie>();
        Assert.Equal(MetadataStatus.Pending, movie.MetadataStatus);
        Assert.Equal(45745, movie.TmdbId);   // remembered, so the retry skips the search

        _images.Fail = false;
        await _service.ProcessPendingAsync();
        Assert.Equal(MetadataStatus.Matched, (await Single<Movie>()).MetadataStatus);
    }

    [Fact]
    public async Task Local_poster_wins_over_tmdb()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        var poster = _disk.Create(@"Movies\Sintel (2010)\poster.jpg")[0];

        await _service.ProcessPendingAsync();

        var movie = await Single<Movie>();
        Assert.Equal(poster, movie.PosterPath);
        Assert.Equal(["movie/45745/backdrop w1280"], _images.Downloads);   // poster not downloaded
    }

    [Fact]
    public async Task Folder_art_in_the_library_root_is_not_used_for_loose_files()
    {
        await ScanMovies("Sintel.2010.1080p.mkv");
        _disk.Create(@"Movies\folder.jpg");

        await _service.ProcessPendingAsync();

        Assert.Equal(@"C:\cache\movie\45745\poster.jpg", (await Single<Movie>()).PosterPath);
    }

    [Fact]
    public async Task Missing_movies_are_skipped()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        _disk.Delete(@"Movies\Sintel (2010)");
        await _scanner.ScanAsync();

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal(0, summary!.Matched);
        Assert.Empty(_tmdb.Calls);
    }

    // ---------------------------------------------------------------- offline and failures

    [Fact]
    public async Task Offline_leaves_everything_pending()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        _tmdb.Online = false;

        var summary = await _service.ProcessPendingAsync();

        Assert.Null(summary);
        Assert.Equal(["test"], _tmdb.Calls);
        Assert.Equal(MetadataStatus.Pending, (await Single<Movie>()).MetadataStatus);
    }

    [Fact]
    public async Task Nothing_pending_means_no_network_at_all()
    {
        var summary = await _service.ProcessPendingAsync();

        Assert.Equal(0, summary!.Matched);
        Assert.Empty(_tmdb.Calls);
    }

    [Fact]
    public async Task No_api_key_does_nothing()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        _tmdb.IsConfigured = false;

        Assert.Null(await _service.ProcessPendingAsync());
        Assert.Empty(_tmdb.Calls);
    }

    [Fact]
    public async Task Request_errors_leave_items_pending_and_stop_after_a_few()
    {
        await ScanMovies(Enumerable.Range(1, 8).Select(i => $@"Film {i} (2010)\Film {i} (2010).mkv").ToArray());
        _tmdb.FailEveryRequest = true;

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal(5, summary!.Failed);   // gave up after five in a row instead of trying all eight
        Assert.All(await All<Movie>(), m => Assert.Equal(MetadataStatus.Pending, m.MetadataStatus));
    }

    [Fact]
    public async Task Reports_progress()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv", @"Other (2001)\Other (2001).mkv");
        var reports = new List<ScanProgress>();

        await _service.ProcessPendingAsync(new SyncProgress(reports.Add));

        Assert.Equal([0, 1, 2], reports.Select(r => r.Done));
        Assert.All(reports, r => Assert.Equal(2, r.Total));
    }

    // ---------------------------------------------------------------- TV

    [Fact]
    public async Task Matches_a_show_with_seasons_and_episodes()
    {
        await ScanTv(@"Breaking Bad (2008)\Season 01\Breaking Bad S01E01.mkv",
                     @"Breaking Bad (2008)\Season 01\Breaking Bad S01E02.mkv");

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal((1, 2), (summary!.Matched, summary.EpisodesUpdated));
        await using var db = _db.CreateDbContext();
        var series = await db.Series.Include(s => s.Seasons).ThenInclude(s => s.Episodes).SingleAsync();
        Assert.Equal(MetadataStatus.Matched, series.MetadataStatus);
        Assert.Equal((1396, "TV-MA", "Drama, Crime"), (series.TmdbId!.Value, series.ContentRating, series.Genres));
        Assert.Equal(@"C:\cache\tv\1396\poster.jpg", series.PosterPath);

        var season = series.Seasons.Single();
        Assert.Equal(("Season 1", @"C:\cache\tv\1396\season-01.jpg"), (season.Name, season.PosterPath));

        var pilot = season.Episodes.Single(e => e.EpisodeNumber == 1);
        Assert.Equal("Pilot", pilot.Title);
        Assert.Equal(new DateOnly(2008, 1, 20), pilot.AirDate);
        Assert.Equal(58, pilot.RuntimeMinutes);
        Assert.Equal(@"C:\cache\tv\1396\s01e01.jpg", pilot.StillPath);
    }

    [Fact]
    public async Task Double_episode_file_gets_both_titles_and_runtimes()
    {
        await ScanTv(@"Breaking Bad (2008)\Season 01\Breaking Bad S01E02-E03.mkv");

        await _service.ProcessPendingAsync();

        var episode = await Single<Episode>();
        Assert.Equal("Cat's in the Bag... / ...And the Bag's in the River", episode.Title);
        Assert.Equal(96, episode.RuntimeMinutes);
        Assert.Equal("Cleanup.", episode.Overview);
    }

    [Fact]
    public async Task New_episodes_of_a_matched_show_get_details_on_the_next_run()
    {
        await ScanTv(@"Breaking Bad (2008)\Season 01\Breaking Bad S01E01.mkv");
        await _service.ProcessPendingAsync();
        _tmdb.Calls.Clear();

        _disk.Create(@"TV\Breaking Bad (2008)\Season 01\Breaking Bad S01E02.mkv");
        await _scanner.ScanAsync();
        var summary = await _service.ProcessPendingAsync();

        Assert.Equal(1, summary!.EpisodesUpdated);
        Assert.DoesNotContain("show 1396", _tmdb.Calls);   // the show itself is not fetched again
        Assert.Contains("season 1396/1", _tmdb.Calls);
        Assert.All(await All<Episode>(), e => Assert.NotNull(e.Title));
    }

    [Fact]
    public async Task Season_tmdb_does_not_know_is_skipped_without_failing()
    {
        await ScanTv(@"Breaking Bad (2008)\Season 09\Breaking Bad S09E01.mkv");

        var summary = await _service.ProcessPendingAsync();

        Assert.Equal((1, 0), (summary!.Matched, summary.EpisodesUpdated));
        Assert.Null((await Single<Episode>()).Title);
    }

    // ---------------------------------------------------------------- Fix Match

    [Fact]
    public async Task Search_returns_candidates_with_thumbnail_urls()
    {
        var results = await _service.SearchAsync(LibraryKind.Movies, "sintel", null);

        var c = Assert.Single(results);
        Assert.Equal((45745, "Sintel", 2010), (c.TmdbId, c.Title, c.Year));
        Assert.Equal("https://image.tmdb.org/t/p/w92/sintel.jpg", c.PosterUrl);
    }

    [Fact]
    public async Task Apply_match_marks_manual_and_it_is_never_redone()
    {
        await ScanMovies(@"Home Video (2015)\Home Video (2015).mkv");
        await _service.ProcessPendingAsync();   // NotFound
        var id = (await Single<Movie>()).Id;

        await _service.ApplyMatchAsync(LibraryKind.Movies, id, 45745);

        var movie = await Single<Movie>();
        Assert.Equal((MetadataStatus.Manual, 45745, "Sintel"), (movie.MetadataStatus, movie.TmdbId!.Value, movie.Title));

        _tmdb.Calls.Clear();
        await _service.ProcessPendingAsync();
        Assert.Empty(_tmdb.Calls);
    }

    [Fact]
    public async Task Apply_match_with_an_unknown_id_throws_and_changes_nothing()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        var id = (await Single<Movie>()).Id;

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApplyMatchAsync(LibraryKind.Movies, id, 999));
        Assert.Equal(MetadataStatus.Pending, (await Single<Movie>()).MetadataStatus);
    }

    [Fact]
    public async Task Apply_match_works_for_shows()
    {
        await ScanTv(@"Odd Folder\Season 01\Odd S01E01.mkv");
        await _service.ProcessPendingAsync();
        var id = (await Single<Series>()).Id;

        await _service.ApplyMatchAsync(LibraryKind.TvShows, id, 1396);

        var series = await Single<Series>();
        Assert.Equal((MetadataStatus.Manual, "Breaking Bad"), (series.MetadataStatus, series.Title));
        Assert.Equal("Pilot", (await Single<Episode>()).Title);
    }

    // ---------------------------------------------------------------- Refresh

    [Fact]
    public async Task Refresh_fetches_again_with_the_known_id_and_keeps_manual()
    {
        await ScanMovies(@"Home Video (2015)\Home Video (2015).mkv");
        var id = (await Single<Movie>()).Id;
        await _service.ApplyMatchAsync(LibraryKind.Movies, id, 45745);
        _tmdb.MovieDetails[45745] = _tmdb.MovieDetails[45745] with { Overview = "Updated overview." };
        _tmdb.Calls.Clear();

        var found = await _service.RefreshAsync(LibraryKind.Movies, id);

        Assert.True(found);
        Assert.DoesNotContain(_tmdb.Calls, c => c.StartsWith("search"));
        var movie = await Single<Movie>();
        Assert.Equal(("Updated overview.", MetadataStatus.Manual), (movie.Overview, movie.MetadataStatus));
    }

    [Fact]
    public async Task Refresh_searches_again_for_a_not_found_item()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        await using (var db = _db.CreateDbContext())
            await db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.MetadataStatus, MetadataStatus.NotFound));

        Assert.True(await _service.RefreshAsync(LibraryKind.Movies, (await Single<Movie>()).Id));
        Assert.Equal(MetadataStatus.Matched, (await Single<Movie>()).MetadataStatus);
    }

    [Fact]
    public async Task Refresh_offline_throws_a_readable_message()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        _tmdb.Online = false;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.RefreshAsync(LibraryKind.Movies, 1));
        Assert.Contains("can't be reached", ex.Message);
    }

    // ---------------------------------------------------------------- Refresh all

    [Fact]
    public async Task Refresh_all_redoes_matched_not_found_and_manual_items()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv", @"Home Video (2015)\Home Video (2015).mkv");
        await ScanTv(@"Breaking Bad\Season 01\Breaking Bad S01E01.mkv");
        await _service.ProcessPendingAsync();   // Sintel and the show matched, Home Video not found
        _tmdb.MovieDetails[45745] = _tmdb.MovieDetails[45745] with { Overview = "Updated overview." };
        _tmdb.Calls.Clear();

        var summary = await _service.RefreshAllAsync();

        Assert.Equal((2, 1), (summary!.Matched, summary.NotFound));
        Assert.Contains(_tmdb.Calls, c => c.Contains("Home Video"));   // searched again
        var sintel = (await All<Movie>()).Single(m => m.TmdbId == 45745);
        Assert.Equal(("Updated overview.", MetadataStatus.Matched), (sintel.Overview, sintel.MetadataStatus));
    }

    [Fact]
    public async Task Refresh_all_keeps_manual_matches_manual()
    {
        await ScanMovies(@"Home Video (2015)\Home Video (2015).mkv");
        await _service.ApplyMatchAsync(LibraryKind.Movies, (await Single<Movie>()).Id, 45745);
        _tmdb.Calls.Clear();

        await _service.RefreshAllAsync();

        Assert.DoesNotContain(_tmdb.Calls, c => c.StartsWith("search"));
        Assert.Equal((MetadataStatus.Manual, 45745), ((await Single<Movie>()).MetadataStatus, (await Single<Movie>()).TmdbId!.Value));
    }

    [Fact]
    public async Task Refresh_all_skips_missing_items()
    {
        await ScanMovies(@"Sintel (2010)\Sintel (2010).mkv");
        await using (var db = _db.CreateDbContext())
            await db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.IsMissing, true));
        _tmdb.Calls.Clear();

        await _service.RefreshAllAsync();

        Assert.DoesNotContain(_tmdb.Calls, c => c.Contains("Sintel") || c.Contains("45745"));
    }

    [Theory]
    [InlineData(true, TmdbConnection.Connected)]
    [InlineData(false, TmdbConnection.Unreachable)]
    public async Task Check_connection_reports_the_api_state(bool online, TmdbConnection expected)
    {
        _tmdb.Online = online;
        Assert.Equal(expected, await _service.CheckConnectionAsync());
    }

    // ---------------------------------------------------------------- helpers

    private async Task ScanMovies(params string[] files)
    {
        _disk.Create(files.Select(f => Path.Combine("Movies", f)).ToArray());
        await new LibraryFolderService(_db).AddAsync(_disk.PathOf("Movies"), LibraryKind.Movies);
        await _scanner.ScanAsync();
    }

    private async Task ScanTv(params string[] files)
    {
        _disk.Create(files.Select(f => Path.Combine("TV", f)).ToArray());
        await new LibraryFolderService(_db).AddAsync(_disk.PathOf("TV"), LibraryKind.TvShows);
        await _scanner.ScanAsync();
    }

    private async Task<T> Single<T>() where T : class
    {
        await using var db = _db.CreateDbContext();
        return await db.Set<T>().SingleAsync();
    }

    private async Task<List<T>> All<T>() where T : class
    {
        await using var db = _db.CreateDbContext();
        return await db.Set<T>().ToListAsync();
    }

    /// <summary>Progress&lt;T&gt; posts to the thread pool; this one reports inline so the test can assert in order.</summary>
    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
