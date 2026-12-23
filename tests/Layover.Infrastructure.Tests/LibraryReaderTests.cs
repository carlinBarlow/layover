using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

/// <summary>Real scanner fills the database from a temp folder tree; the reader is checked against it.</summary>
public sealed class LibraryReaderTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private TestDatabase _db = null!;
    private LibraryScanner _scanner = null!;
    private LibraryReader _reader = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _scanner = new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance);
        _reader = new LibraryReader(_db);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- grids

    [Fact]
    public async Task Movies_leave_out_missing_files()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        _disk.Delete(@"Movies\Beta (2002)");
        await _scanner.ScanAsync();

        var movies = await _reader.GetMoviesAsync();

        Assert.Equal(["Alpha"], movies.Select(m => m.Title));
        Assert.Equal(2001, movies[0].Year);
        Assert.Equal(LibraryItemKind.Movie, movies[0].Kind);
    }

    [Fact]
    public async Task Movies_on_an_unplugged_drive_stay_and_are_flagged()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv");
        _disk.Delete("Movies");
        await _scanner.ScanAsync();   // library unavailable: nothing marked missing

        var movie = Assert.Single(await _reader.GetMoviesAsync());
        Assert.True(movie.IsUnavailable);
    }

    [Fact]
    public async Task Movies_carry_watch_progress()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        var (alpha, beta) = (await IdOf<Movie>("Alpha"), await IdOf<Movie>("Beta"));
        await AddState(MediaKind.Movie, alpha, position: 30, duration: 120);
        await AddState(MediaKind.Movie, beta, position: 0, duration: 100, watched: true);

        var movies = (await _reader.GetMoviesAsync()).ToDictionary(m => m.Title);

        Assert.Equal(0.25, movies["Alpha"].Progress);
        Assert.False(movies["Alpha"].IsWatched);
        Assert.True(movies["Beta"].IsWatched);
    }

    [Fact]
    public async Task Shows_count_episodes_and_are_watched_only_when_every_episode_is()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv", @"Show (2020)\Season 01\Show S01E02.mkv");
        var episodeIds = await Ids<Episode>();

        await AddState(MediaKind.Episode, episodeIds[0], 0, 100, watched: true);
        Assert.False(Assert.Single(await _reader.GetShowsAsync()).IsWatched);

        await AddState(MediaKind.Episode, episodeIds[1], 0, 100, watched: true);
        var show = Assert.Single(await _reader.GetShowsAsync());
        Assert.True(show.IsWatched);
        Assert.Equal(2, show.EpisodeCount);
        Assert.Equal(LibraryItemKind.Series, show.Kind);
    }

    [Fact]
    public async Task Show_date_added_follows_its_newest_episode()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        await using (var db = _db.CreateDbContext())
            await db.Episodes.ExecuteUpdateAsync(s => s.SetProperty(e => e.DateAddedUtc, new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc)));

        Assert.Equal(2030, Assert.Single(await _reader.GetShowsAsync()).DateAddedUtc.Year);
    }

    // ---------------------------------------------------------------- home

    [Fact]
    public async Task Home_knows_when_there_are_no_libraries()
    {
        var home = await _reader.GetHomeAsync();

        Assert.False(home.HasLibraries);
        Assert.Empty(home.RecentMovies);
        Assert.Empty(home.ContinueWatching);
    }

    [Fact]
    public async Task Continue_watching_lists_started_items_newest_first()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv", @"Gamma (2003)\Gamma (2003).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E02.mkv");
        await AddState(MediaKind.Movie, await IdOf<Movie>("Alpha"), 600_000, 4_320_000, played: 1);
        await AddState(MediaKind.Movie, await IdOf<Movie>("Beta"), 100, 1000, watched: true, played: 3);   // finished: not listed
        await AddState(MediaKind.Episode, (await Ids<Episode>())[0], 50, 100, played: 2);

        var home = await _reader.GetHomeAsync();

        Assert.Equal(["Show", "Alpha"], home.ContinueWatching.Select(c => c.Title));
        var episode = home.ContinueWatching[0];
        Assert.Equal((LibraryItemKind.Episode, "S01E02", 0.5), (episode.Kind, episode.Subtitle, episode.Progress));
        Assert.NotNull(episode.SeriesId);
        Assert.Equal("1h 2m left", home.ContinueWatching[1].Subtitle);
    }

    [Fact]
    public async Task Recently_added_rows_are_newest_first()
    {
        await AddMovies(@"Old (2001)\Old (2001).mkv", @"New (2002)\New (2002).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv", @"Show (2020)\Season 01\Show S01E02.mkv");
        await using (var db = _db.CreateDbContext())
        {
            await db.Movies.Where(m => m.Title == "Old").ExecuteUpdateAsync(s => s.SetProperty(m => m.DateAddedUtc, DateTime.UnixEpoch));
            await db.Episodes.Where(e => e.EpisodeNumber == 1).ExecuteUpdateAsync(s => s.SetProperty(e => e.DateAddedUtc, DateTime.UnixEpoch));
            await db.Episodes.Where(e => e.EpisodeNumber == 2).ExecuteUpdateAsync(s => s.SetProperty(e => e.Title, "The Second"));
        }

        var home = await _reader.GetHomeAsync();

        Assert.True(home.HasLibraries);
        Assert.Equal(["New", "Old"], home.RecentMovies.Select(m => m.Title));
        Assert.Equal(["S01E02 · The Second", "S01E01"], home.RecentEpisodes.Select(e => e.Subtitle));
        Assert.All(home.RecentEpisodes, e => Assert.Equal("Show", e.Title));
    }

    [Fact]
    public async Task Episode_card_falls_back_to_the_show_backdrop()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        await using (var db = _db.CreateDbContext())
            await db.Series.ExecuteUpdateAsync(s => s.SetProperty(x => x.BackdropPath, @"C:\cache\tv\1\backdrop.jpg"));

        var card = Assert.Single((await _reader.GetHomeAsync()).RecentEpisodes);
        Assert.Equal(@"C:\cache\tv\1\backdrop.jpg", card.ImagePath);
    }

    [Fact]
    public async Task Next_up_lists_the_episode_after_the_furthest_watched_one_per_show_most_recent_first()
    {
        await AddShows(@"Alpha (2020)\Season 01\Alpha S01E01.mkv", @"Alpha (2020)\Season 01\Alpha S01E02.mkv",
                       @"Alpha (2020)\Season 02\Alpha S02E01.mkv",
                       @"Beta (2021)\Season 01\Beta S01E01.mkv", @"Beta (2021)\Season 01\Beta S01E02.mkv");
        await AddState(MediaKind.Episode, await EpisodeId("Alpha", 1, 2), 0, 100, watched: true, played: 1);
        await AddState(MediaKind.Episode, await EpisodeId("Beta", 1, 1), 0, 100, watched: true, played: 2);

        var home = await _reader.GetHomeAsync();

        Assert.Equal(["Beta", "Alpha"], home.NextUp.Select(c => c.Title));
        Assert.Equal(["S01E02", "S02E01"], home.NextUp.Select(c => c.Subtitle));
        Assert.All(home.NextUp, c => Assert.Equal((LibraryItemKind.Episode, 0.0), (c.Kind, c.Progress)));
        Assert.Empty(home.ContinueWatching);
    }

    [Fact]
    public async Task Next_up_leaves_out_shows_in_continue_watching_finished_shows_and_untouched_ones()
    {
        await AddShows(@"Started (2020)\Season 01\Started S01E01.mkv", @"Started (2020)\Season 01\Started S01E02.mkv",
                       @"Finished (2020)\Season 01\Finished S01E01.mkv",
                       @"Untouched (2020)\Season 01\Untouched S01E01.mkv");
        await AddState(MediaKind.Episode, await EpisodeId("Started", 1, 1), 0, 100, watched: true, played: 1);
        await AddState(MediaKind.Episode, await EpisodeId("Started", 1, 2), 40, 100, played: 2);   // in progress
        await AddState(MediaKind.Episode, await EpisodeId("Finished", 1, 1), 0, 100, watched: true, played: 3);

        var home = await _reader.GetHomeAsync();

        Assert.Empty(home.NextUp);
        Assert.Equal(["Started"], home.ContinueWatching.Select(c => c.Title));
    }

    [Fact]
    public async Task Next_up_includes_shows_marked_watched_by_hand()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv", @"Show (2020)\Season 01\Show S01E02.mkv");
        await AddState(MediaKind.Episode, await EpisodeId("Show", 1, 1), 0, 0, watched: true);   // never played here

        var card = Assert.Single((await _reader.GetHomeAsync()).NextUp);
        Assert.Equal("S01E02", card.Subtitle);
    }

    // ---------------------------------------------------------------- details

    [Fact]
    public async Task Movie_detail_includes_file_and_progress()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv");
        var id = await IdOf<Movie>("Alpha");
        await AddState(MediaKind.Movie, id, 1000, 4000);

        var movie = await _reader.GetMovieAsync(id);

        Assert.NotNull(movie);
        Assert.EndsWith("Alpha (2001).mkv", movie.FilePath);
        Assert.Equal((0.25, 1000L), (movie.Progress, movie.PositionMs));
        Assert.Equal(MetadataStatus.Pending, movie.Status);
        Assert.Null(await _reader.GetMovieAsync(9999));
    }

    [Fact]
    public async Task Series_detail_orders_seasons_with_specials_last_and_skips_missing_episodes()
    {
        await AddShows(@"Show (2020)\Specials\Show S00E01.mkv",
                       @"Show (2020)\Season 02\Show S02E01.mkv",
                       @"Show (2020)\Season 01\Show S01E02.mkv",
                       @"Show (2020)\Season 01\Show S01E01.mkv",
                       @"Show (2020)\Season 03\Show S03E01.mkv");
        _disk.Delete(@"TV\Show (2020)\Season 03\Show S03E01.mkv");
        await _scanner.ScanAsync();

        var series = await _reader.GetSeriesAsync((await Ids<Series>())[0]);

        Assert.NotNull(series);
        Assert.Equal(["Season 1", "Season 2", "Specials"], series.Seasons.Select(s => s.Name));   // season 3 has nothing left
        Assert.Equal([1, 2], series.Seasons[0].Episodes.Select(e => e.EpisodeNumber));
        Assert.Null(series.Seasons[0].Episodes[0].Title);   // no metadata yet; the page shows "Episode 1"
    }

    // ---------------------------------------------------------------- player

    [Fact]
    public async Task Playable_movie_has_its_path_and_title()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv");
        var id = await IdOf<Movie>("Alpha");

        var item = await _reader.GetPlayableAsync(MediaKind.Movie, id);

        Assert.NotNull(item);
        Assert.Equal(("Alpha", (string?)null, false), (item.Title, item.Subtitle, item.IsUnavailable));
        Assert.EndsWith("Alpha (2001).mkv", item.FilePath);
        Assert.Null(await _reader.GetPlayableAsync(MediaKind.Movie, 9999));
    }

    [Fact]
    public async Task Playable_episode_is_titled_by_its_show_with_the_episode_below()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E02.mkv");
        await using (var db = _db.CreateDbContext())
            await db.Episodes.ExecuteUpdateAsync(s => s.SetProperty(e => e.Title, "The Second"));
        var id = (await Ids<Episode>())[0];

        var item = await _reader.GetPlayableAsync(MediaKind.Episode, id);

        Assert.NotNull(item);
        Assert.Equal((MediaKind.Episode, "Show", "S01E02 · The Second"), (item.Kind, item.Title, item.Subtitle));
        Assert.Null(await _reader.GetPlayableAsync(MediaKind.Episode, 9999));
    }

    [Fact]
    public async Task Playable_episode_and_series_detail_carry_the_show_intro_times()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        var seriesId = (await Ids<Series>())[0];
        await new Playback.PlaybackStateService(_db).SetSeriesIntroAsync(seriesId, 45_000, 90_000);

        var item = await _reader.GetPlayableAsync(MediaKind.Episode, (await Ids<Episode>())[0]);
        var series = await _reader.GetSeriesAsync(seriesId);

        Assert.Equal((45_000L, 90_000L), (item!.IntroStartMs, item.IntroEndMs));
        Assert.Equal((45_000L, 90_000L), (series!.IntroStartMs, series.IntroEndMs));
    }

    [Fact]
    public async Task Episode_after_crosses_into_the_next_season_and_ends_after_the_last()
    {
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv", @"Show (2020)\Season 01\Show S01E02.mkv",
                       @"Show (2020)\Season 02\Show S02E01.mkv", @"Show (2020)\Specials\Show S00E01.mkv");
        await using (var db = _db.CreateDbContext())
        {
            await db.Episodes.Where(e => e.SeasonNumber == 2).ExecuteUpdateAsync(s => s
                .SetProperty(e => e.Title, "New Season").SetProperty(e => e.StillPath, @"C:\cache\still.jpg"));
            await db.Series.ExecuteUpdateAsync(s => s.SetProperty(x => x.BackdropPath, @"C:\cache\backdrop.jpg"));
        }

        var first = await _reader.GetEpisodeAfterAsync(await EpisodeId("Show", 1, 1));
        var crossing = await _reader.GetEpisodeAfterAsync(await EpisodeId("Show", 1, 2));
        var last = await _reader.GetEpisodeAfterAsync(await EpisodeId("Show", 2, 1));

        Assert.Equal((await EpisodeId("Show", 1, 2), "S01E02", @"C:\cache\backdrop.jpg"), (first!.EpisodeId, first.Heading, first.ImagePath));
        Assert.Equal(("S02E01 · New Season", @"C:\cache\still.jpg"), (crossing!.Heading, crossing.ImagePath));
        Assert.Null(last);   // the special isn't "after" the regular seasons
        Assert.Null(await _reader.GetEpisodeAfterAsync(9999));
    }

    // ---------------------------------------------------------------- v1.2: filters, collections, queue, search

    [Fact]
    public async Task Cards_carry_genres_and_when_they_were_last_played()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv", @"Show (2020)\Season 01\Show S01E02.mkv");
        var alpha = await IdOf<Movie>("Alpha");
        await using (var db = _db.CreateDbContext())
        {
            await db.Movies.Where(m => m.Id == alpha).ExecuteUpdateAsync(u => u.SetProperty(m => m.Genres, "Drama, Crime"));
            await db.Series.ExecuteUpdateAsync(u => u.SetProperty(s => s.Genres, "Comedy"));
        }
        await AddState(MediaKind.Movie, alpha, position: 30, duration: 120, played: 3);
        var episodes = await Ids<Episode>();
        await AddState(MediaKind.Episode, episodes[0], 0, 100, watched: true, played: 5);
        await AddState(MediaKind.Episode, episodes[1], 0, 100, watched: false, played: 9);

        var movies = (await _reader.GetMoviesAsync()).ToDictionary(m => m.Title);
        var show = Assert.Single(await _reader.GetShowsAsync());

        Assert.Equal(("Drama, Crime", true, 3), (movies["Alpha"].Genres, movies["Alpha"].IsStarted, movies["Alpha"].LastPlayedUtc!.Value.Day));
        Assert.Equal((null, false, null), (movies["Beta"].Genres, movies["Beta"].IsStarted, movies["Beta"].LastPlayedUtc));
        Assert.Equal(("Comedy", true, 9), (show.Genres, show.IsStarted, show.LastPlayedUtc!.Value.Day));   // started: one watched of two
    }

    [Fact]
    public async Task Flight_queue_lists_items_in_order_with_the_time_left()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        var (alpha, beta, episode) = (await IdOf<Movie>("Alpha"), await IdOf<Movie>("Beta"), (await Ids<Episode>())[0]);
        await using (var db = _db.CreateDbContext())
        {
            await db.Movies.ExecuteUpdateAsync(u => u.SetProperty(m => m.RuntimeMinutes, 100));
            await db.Episodes.ExecuteUpdateAsync(u => u.SetProperty(e => e.RuntimeMinutes, 45));
        }
        await AddState(MediaKind.Movie, beta, position: 60 * 60_000, duration: 100 * 60_000);   // 40 minutes left
        var collections = new CollectionService(_db);
        await collections.AddToFlightQueueAsync(LibraryItemKind.Movie, [beta]);
        await collections.AddToFlightQueueAsync(LibraryItemKind.Episode, [episode]);
        await collections.AddToFlightQueueAsync(LibraryItemKind.Movie, [alpha, 9999]);   // 9999 isn't in the library

        var queue = await _reader.GetFlightQueueAsync();

        Assert.Equal(["Beta", "Show", "Alpha"], queue.Items.Select(i => i.Title));
        Assert.Equal(["40m left", "2001 · 1h 40m"], new[] { queue.Items[0].Subtitle, queue.Items[2].Subtitle });
        Assert.Equal(40 + 45 + 100, queue.MinutesLeft);
        Assert.Equal(["Beta", "Show", "Alpha"], (await _reader.GetHomeAsync()).FlightQueue.Select(i => i.Title));
    }

    [Fact]
    public async Task Collections_count_and_show_only_what_is_still_in_the_library()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        var (alpha, beta, show) = (await IdOf<Movie>("Alpha"), await IdOf<Movie>("Beta"), (await Ids<Series>())[0]);
        await using (var db = _db.CreateDbContext())
            await db.Movies.Where(m => m.Id == alpha).ExecuteUpdateAsync(u => u.SetProperty(m => m.PosterPath, @"C:\cache\alpha.jpg"));

        var collections = new CollectionService(_db);
        var mixed = await collections.CreateAsync("Mixed");
        var empty = await collections.CreateAsync("Empty");
        await collections.SetMembershipAsync(LibraryItemKind.Movie, alpha, [mixed]);
        await collections.SetMembershipAsync(LibraryItemKind.Movie, beta, [mixed]);
        await collections.SetMembershipAsync(LibraryItemKind.Series, show, [mixed]);
        await collections.SetMembershipAsync(LibraryItemKind.Movie, 9999, [mixed]);
        await collections.AddToFlightQueueAsync(LibraryItemKind.Movie, [alpha]);   // the queue isn't listed

        var cards = await _reader.GetCollectionsAsync();
        var detail = await _reader.GetCollectionAsync(mixed);

        Assert.Equal([("Empty", 0), ("Mixed", 3)], cards.Select(c => (c.Name, c.ItemCount)));
        Assert.Equal([@"C:\cache\alpha.jpg"], cards[1].PosterPaths);
        Assert.Equal(["Alpha", "Beta", "Show"], detail!.Items.Select(i => i.Title).Order());
        Assert.Equal(LibraryItemKind.Series, detail.Items.Single(i => i.Title == "Show").Kind);
        Assert.Empty((await _reader.GetCollectionAsync(empty))!.Items);
        Assert.Null(await _reader.GetCollectionAsync(9999));
    }

    [Fact]
    public async Task Search_entries_cover_movies_shows_and_named_episodes()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv");
        await AddShows(@"Show (2020)\Season 02\Show S02E03.mkv", @"Show (2020)\Season 02\Show S02E04.mkv");
        var episodes = await Ids<Episode>();
        await using (var db = _db.CreateDbContext())
            await db.Episodes.Where(e => e.Id == episodes[0]).ExecuteUpdateAsync(u => u.SetProperty(e => e.Title, "The Heist"));

        var entries = await _reader.GetSearchEntriesAsync();

        Assert.Equal(["Movie Alpha 2001", "Series Show 2020", "Episode The Heist Show · S02E03"],
                     entries.Select(e => $"{e.Kind} {e.Title} {e.Context}"));
        var heist = entries.Single(e => e.Kind == LibraryItemKind.Episode);
        Assert.Equal(((await Ids<Series>())[0], 2), (heist.SeriesId, heist.SeasonNumber));
    }

    [Fact]
    public async Task Find_by_tmdb_id_matches_the_kind_and_skips_missing_titles()
    {
        // Radarr's {tmdb-} folder tag and Jellyfin's [tmdbid-] tag both set the id at scan time
        await AddMovies(@"Alpha (2001) {tmdb-11}\Alpha (2001).mkv", @"Beta (2002) {tmdb-33}\Beta (2002).mkv");
        await AddShows(@"Show (2020) [tmdbid-11]\Season 01\Show S01E01.mkv");
        _disk.Delete(@"Movies\Beta (2002) {tmdb-33}");
        await _scanner.ScanAsync();

        int alpha;
        await using (var db = _db.CreateDbContext())
            alpha = await db.Movies.Where(m => m.Title == "Alpha").Select(m => m.Id).SingleAsync();
        Assert.Equal(alpha, await _reader.FindByTmdbIdAsync(LibraryItemKind.Movie, 11));
        Assert.Equal((await Ids<Series>())[0], await _reader.FindByTmdbIdAsync(LibraryItemKind.Series, 11));
        Assert.Null(await _reader.FindByTmdbIdAsync(LibraryItemKind.Movie, 33));   // missing
        Assert.Null(await _reader.FindByTmdbIdAsync(LibraryItemKind.Series, 99));

        var ids = await _reader.GetTmdbIdsAsync();
        Assert.Equal([11], ids.Movies);
        Assert.Equal([11], ids.Shows);
    }

    [Fact]
    public async Task Media_files_list_everything_with_availability_and_queue_flags()
    {
        await AddMovies(@"Alpha (2001)\Alpha (2001).mkv", @"Beta (2002)\Beta (2002).mkv");
        await AddShows(@"Show (2020)\Season 01\Show S01E01.mkv");
        var (alpha, episode) = (await IdOf<Movie>("Alpha"), (await Ids<Episode>())[0]);
        await new CollectionService(_db).AddToFlightQueueAsync(LibraryItemKind.Episode, [episode]);
        _disk.Delete("Movies");
        await _scanner.ScanAsync();   // the Movies library is now unplugged

        var files = (await _reader.GetMediaFilesAsync()).ToDictionary(f => (f.Kind, f.Id));

        Assert.Equal(3, files.Count);
        Assert.False(files[(MediaKind.Movie, alpha)].IsAvailable);
        Assert.True(files[(MediaKind.Episode, episode)] is { IsAvailable: true, InFlightQueue: true });
        Assert.EndsWith("Show S01E01.mkv", files[(MediaKind.Episode, episode)].FilePath);
        Assert.Equal(3, files[(MediaKind.Episode, episode)].FileSize);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<int> EpisodeId(string show, int season, int episode)
    {
        await using var db = _db.CreateDbContext();
        return await db.Episodes
            .Where(e => e.SeasonNumber == season && e.EpisodeNumber == episode && db.Series.Any(s => s.Id == e.SeriesId && s.Title == show))
            .Select(e => e.Id).SingleAsync();
    }

    private async Task AddMovies(params string[] files)
    {
        _disk.Create(files.Select(f => Path.Combine("Movies", f)).ToArray());
        await new LibraryFolderService(_db).AddAsync(_disk.PathOf("Movies"), LibraryKind.Movies);
        await _scanner.ScanAsync();
    }

    private async Task AddShows(params string[] files)
    {
        _disk.Create(files.Select(f => Path.Combine("TV", f)).ToArray());
        await new LibraryFolderService(_db).AddAsync(_disk.PathOf("TV"), LibraryKind.TvShows);
        await _scanner.ScanAsync();
    }

    private async Task AddState(MediaKind kind, int mediaId, long position, long duration, bool watched = false, int played = 0)
    {
        await using var db = _db.CreateDbContext();
        db.PlaybackStates.Add(new PlaybackState
        {
            Kind = kind, MediaId = mediaId, PositionMs = position, DurationMs = duration, IsWatched = watched,
            LastPlayedUtc = played > 0 ? new DateTime(2026, 1, played, 0, 0, 0, DateTimeKind.Utc) : null,
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> IdOf<T>(string title) where T : Movie
    {
        await using var db = _db.CreateDbContext();
        return await db.Movies.Where(m => m.Title == title).Select(m => m.Id).SingleAsync();
    }

    private async Task<List<int>> Ids<T>() where T : class
    {
        await using var db = _db.CreateDbContext();
        return typeof(T) == typeof(Episode)
            ? await db.Episodes.OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).Select(e => e.Id).ToListAsync()
            : await db.Series.Select(s => s.Id).ToListAsync();
    }
}
