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

    // ---------------------------------------------------------------- helpers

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
