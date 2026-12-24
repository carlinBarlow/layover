using System.Text.Json.Nodes;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Core.Settings;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Metadata;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

/// <summary>The real library reader over an in memory database, with a pretend TMDB, Radarr and Sonarr.</summary>
public sealed class RecommendationServiceTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempFolder _disk = new();
    private readonly FakeSuggestions _tmdb = new();
    private readonly FakeTmdbApi _tmdbKey = new();
    private readonly FakeDownloads _downloads = new();
    private readonly Settings _settings = new();
    private readonly Clock _clock = new(Now);
    private TestDatabase _db = null!;
    private RecommendationService _service = null!;
    private int _folderId;

    private string CachePath => _disk.PathOf("recommendations.json");

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        await using var db = _db.CreateDbContext();
        var folder = new LibraryFolder { Path = @"F:\Media", Kind = LibraryKind.Movies };
        db.LibraryFolders.Add(folder);
        await db.SaveChangesAsync();
        _folderId = folder.Id;
        _service = NewService();
    }

    private RecommendationService NewService() =>
        new(new LibraryReader(_db), _downloads, _tmdbKey, _tmdb, _settings, _db, NullLogger<RecommendationService>.Instance, _clock, CachePath);

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- rows

    [Fact]
    public async Task Rows_come_from_watched_titles_and_leave_out_owned_requested_and_hidden()
    {
        await WatchedMovies(1, 2, 3);
        await AddMovie(50, "Owned already");   // in the library, but never played and old: not a seed
        _tmdb.Movies[1] = [Item(10), Item(50), Item(11), Item(12)];
        _tmdb.Movies[2] = [Item(11), Item(13)];
        _tmdb.Movies[3] = [Item(14)];
        _downloads.Requested = new RequestedIds(new HashSet<int> { 13 }, new HashSet<int>());
        await _service.HideAsync(BrowseKind.Movie, 14);

        var set = await _service.GetAsync(movies: true, shows: true);

        Assert.Equal([11, 10, 12], set.Movies.Select(r => r.Item.TmdbId));   // 11 has two seeds behind it
        Assert.Equal("Because you watched Movie 2 and Movie 1", set.Movies[0].Reason);   // movie 2 lists it first
        Assert.Equal("Because you watched Movie 1", set.Movies[1].Reason);
        Assert.Empty(set.Shows);
    }

    [Fact]
    public async Task Because_rows_follow_the_most_recently_watched_titles()
    {
        await WatchedMovies(1, 2, 3);   // movie 1 played most recently
        _tmdb.Movies[1] = Enumerable.Range(100, 6).Select(i => Item(i)).ToArray();
        _tmdb.Movies[2] = [Item(200), Item(201)];   // too few for a row of its own
        _tmdb.Movies[3] = Enumerable.Range(300, 6).Select(i => Item(i)).ToArray();   // played longest ago: no row

        var set = await _service.GetAsync(true, true);

        var row = Assert.Single(set.Because);
        Assert.Equal("Because you watched Movie 1", row.Title);
        Assert.Equal(Enumerable.Range(100, 6), row.Items.Select(r => r.Item.TmdbId));
    }

    [Fact]
    public async Task Only_the_kinds_shown_are_asked_about()
    {
        await WatchedMovies(1, 2, 3);
        await WatchedShow(7, watched: 2, of: 3);

        await _service.GetAsync(movies: false, shows: true);   // one show isn't enough seeds

        Assert.Empty(_tmdb.Calls);
    }

    [Fact]
    public async Task A_new_library_gets_nothing_and_asks_nothing()
    {
        await WatchedMovies(1, 2);
        Assert.Same(RecommendationSet.Empty, await _service.GetAsync(true, true));
        Assert.Empty(_tmdb.Calls);
    }

    // ---------------------------------------------------------------- calls and the cache

    [Fact]
    public async Task A_second_visit_within_a_day_makes_no_calls()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Movies[1] = [Item(10)];

        await _service.GetAsync(true, true);
        Assert.Equal(["Movie 1", "Movie 2", "Movie 2 similar", "Movie 3", "Movie 3 similar"], _tmdb.Calls.Order());

        _tmdb.Calls.Clear();
        _clock.Advance(TimeSpan.FromHours(23));
        var again = await NewService().GetAsync(true, true);   // a fresh start reads the file
        Assert.Empty(_tmdb.Calls);
        Assert.Equal([10], again.Movies.Select(r => r.Item.TmdbId));

        _clock.Advance(TimeSpan.FromHours(2));
        await _service.GetAsync(true, true);
        Assert.Contains("Movie 1", _tmdb.Calls);
    }

    [Fact]
    public async Task No_recommendations_falls_back_to_similar_titles()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Similar[1] = [Item(20)];

        var set = await _service.GetAsync(true, true);

        Assert.Equal([20], set.Movies.Select(r => r.Item.TmdbId));
    }

    [Fact]
    public async Task A_failed_call_keeps_the_old_answer()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Movies[1] = [Item(10)];
        await _service.GetAsync(true, true);

        _clock.Advance(TimeSpan.FromDays(2));
        _tmdb.Fail = true;
        var set = await _service.GetAsync(true, true);

        Assert.Equal([10], set.Movies.Select(r => r.Item.TmdbId));
    }

    [Fact]
    public async Task Radarr_not_running_still_gives_rows()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Movies[1] = [Item(10)];
        _downloads.Fail = true;

        Assert.Single((await _service.GetAsync(true, true)).Movies);
    }

    [Fact]
    public async Task Seeds_that_drop_out_are_pruned_and_a_new_language_starts_afresh()
    {
        await WatchedMovies(1, 2, 3);
        await _service.GetAsync(true, true);
        Assert.Contains("Movie:3", File.ReadAllText(CachePath));

        await using (var db = _db.CreateDbContext())
        {
            db.Movies.Remove(db.Movies.Single(m => m.TmdbId == 3));
            await db.SaveChangesAsync();
        }
        await WatchedMovies(4);
        await _service.GetAsync(true, true);
        var keys = JsonNode.Parse(File.ReadAllText(CachePath))!["Seeds"]!.AsObject().Select(kv => kv.Key).Order();
        Assert.Equal(["Movie:1", "Movie:2", "Movie:4"], keys);

        _tmdb.Calls.Clear();
        _settings.Current.MetadataLanguage = "fr-FR";
        await _service.GetAsync(true, true);
        Assert.Contains("Movie 1", _tmdb.Calls);
    }

    // ---------------------------------------------------------------- settings and hiding

    [Fact]
    public async Task Turning_it_off_shows_nothing_and_deletes_the_cache()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Movies[1] = [Item(10)];
        await _service.GetAsync(true, true);
        var version = _service.Version;

        await _service.SetEnabledAsync(false);

        Assert.False(_settings.Current.RecommendationsEnabled);
        Assert.Equal(1, _settings.Saves);
        Assert.False(File.Exists(CachePath));
        Assert.NotEqual(version, _service.Version);
        _tmdb.Calls.Clear();
        Assert.Same(RecommendationSet.Empty, await _service.GetAsync(true, true));
        Assert.Empty(_tmdb.Calls);
    }

    [Fact]
    public async Task No_tmdb_key_shows_nothing()
    {
        await WatchedMovies(1, 2, 3);
        _tmdbKey.IsConfigured = false;
        Assert.Same(RecommendationSet.Empty, await _service.GetAsync(true, true));
    }

    [Fact]
    public async Task Hidden_titles_stay_hidden_until_cleared()
    {
        await WatchedMovies(1, 2, 3);
        _tmdb.Movies[1] = [Item(10), Item(11)];
        await _service.HideAsync(BrowseKind.Movie, 10);
        await _service.HideAsync(BrowseKind.Movie, 10);   // twice is fine
        await _service.HideAsync(BrowseKind.Show, 11);    // a show with the same id doesn't hide the movie

        Assert.Equal([11], (await NewService().GetAsync(true, true)).Movies.Select(r => r.Item.TmdbId));

        var version = _service.Version;
        Assert.Equal(2, await _service.ClearHiddenAsync());
        Assert.NotEqual(version, _service.Version);
        Assert.Equal([10, 11], (await _service.GetAsync(true, true)).Movies.Select(r => r.Item.TmdbId).Order());
    }

    // ---------------------------------------------------------------- library facts

    [Fact]
    public async Task Taste_facts_count_watched_episodes_and_skip_unmatched_titles()
    {
        await WatchedShow(7, watched: 2, of: 3);
        await AddMovie(null, "No match");

        var facts = await new LibraryReader(_db).GetTasteFactsAsync();

        var show = Assert.Single(facts);
        Assert.Equal((BrowseKind.Show, 7, 3, 2, true), (show.Kind, show.TmdbId, show.Episodes, show.WatchedEpisodes, show.Started));
        Assert.Equal(Now.AddDays(-1), show.LastPlayedUtc);
    }

    // ---------------------------------------------------------------- helpers

    private static BrowseItem Item(int id, BrowseKind kind = BrowseKind.Movie) => new(kind, id, $"Title {id}", 2000, null, null, 7, 500);

    /// <summary>Watched movies with these TMDB ids; the first was played most recently.</summary>
    private async Task WatchedMovies(params int[] tmdbIds)
    {
        foreach (var (tmdbId, i) in tmdbIds.Select((id, i) => (id, i)))
        {
            var id = await AddMovie(tmdbId, $"Movie {tmdbId}");
            await using var db = _db.CreateDbContext();
            db.PlaybackStates.Add(new PlaybackState
            {
                Kind = MediaKind.Movie, MediaId = id, IsWatched = true, DurationMs = 100, LastPlayedUtc = Now.AddDays(-(i + 1)),
            });
            await db.SaveChangesAsync();
        }
    }

    private async Task<int> AddMovie(int? tmdbId, string title)
    {
        await using var db = _db.CreateDbContext();
        var movie = new Movie
        {
            LibraryFolderId = _folderId, FilePath = $@"F:\Media\{title}.mkv", Title = title, SortTitle = title, TmdbId = tmdbId,
            DateAddedUtc = Now.AddDays(-400),
        };
        db.Movies.Add(movie);
        await db.SaveChangesAsync();
        return movie.Id;
    }

    private async Task WatchedShow(int tmdbId, int watched, int of)
    {
        await using var db = _db.CreateDbContext();
        var series = new Series { LibraryFolderId = _folderId, FolderPath = $@"F:\TV\Show {tmdbId}", Title = $"Show {tmdbId}", SortTitle = "Show",
                                  TmdbId = tmdbId, DateAddedUtc = Now.AddDays(-400) };
        db.Series.Add(series);
        await db.SaveChangesAsync();
        var season = new Season { SeriesId = series.Id, SeasonNumber = 1 };
        db.Seasons.Add(season);
        await db.SaveChangesAsync();

        for (var n = 1; n <= of; n++)
        {
            var episode = new Episode { SeriesId = series.Id, SeasonId = season.Id, SeasonNumber = 1, EpisodeNumber = n,
                                        FilePath = $@"F:\TV\Show {tmdbId}\E{n}.mkv", DateAddedUtc = Now.AddDays(-400) };
            db.Episodes.Add(episode);
            await db.SaveChangesAsync();
            if (n <= watched)
                db.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Episode, MediaId = episode.Id, IsWatched = true, DurationMs = 100,
                                                          LastPlayedUtc = Now.AddDays(-n) });
        }
        await db.SaveChangesAsync();
    }

    private sealed class Clock(DateTime start) : TimeProvider
    {
        private DateTimeOffset _now = start;
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class Settings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public string? TmdbApiKey => "key";
        public int Saves { get; private set; }
        public Task SaveAsync() { Saves++; return Task.CompletedTask; }
    }

    /// <summary>TMDB's suggestions by seed. Records "Movie 1" or "Movie 1 similar" for each call.</summary>
    private sealed class FakeSuggestions : ITmdbBrowseApi
    {
        public Dictionary<int, BrowseItem[]> Movies { get; } = [];
        public Dictionary<int, BrowseItem[]> Similar { get; } = [];
        public List<string> Calls { get; } = [];
        public bool Fail { get; set; }
        private readonly Lock _lock = new();

        public Task<IReadOnlyList<BrowseItem>> GetSuggestionsAsync(BrowseKind kind, int tmdbId, bool similar, CancellationToken ct)
        {
            lock (_lock) Calls.Add($"{kind} {tmdbId}{(similar ? " similar" : "")}");
            if (Fail) throw new HttpRequestException("No connection");
            var source = similar ? Similar : Movies;
            return Task.FromResult<IReadOnlyList<BrowseItem>>(kind == BrowseKind.Movie && source.TryGetValue(tmdbId, out var items) ? items : []);
        }

        public Task<IReadOnlyList<BrowseItem>> GetListAsync(BrowseList list, int page, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<BrowseItem>> SearchAsync(string query, int page, CancellationToken ct) => throw new NotSupportedException();
        public Task<BrowseDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct) => throw new NotSupportedException();
    }

    /// <summary>Also used by the delete tests, which set <see cref="Forget"/>.</summary>
    internal sealed class FakeDownloads : IDownloadService
    {
        public RequestedIds Requested { get; set; } = RequestedIds.None;
        public bool Fail { get; set; }

        /// <summary>What ForgetAsync does; null throws as if Radarr or Sonarr weren't running.</summary>
        public Func<ArrApp, int?, string, bool>? Forget { get; set; } = (_, _, _) => false;
        public List<(ArrApp App, int? TmdbId, string Folder)> Forgotten { get; } = [];

        public Task<bool> ForgetAsync(ArrApp app, int? tmdbId, string folder, CancellationToken ct = default)
        {
            Forgotten.Add((app, tmdbId, folder));
            return Forget is { } f ? Task.FromResult(f(app, tmdbId, folder)) : throw new ArrException("Sonarr isn't running.");
        }

        public Task<RequestedIds> GetRequestedIdsAsync(CancellationToken ct = default) =>
            Fail ? throw new ArrException("Radarr isn't running.") : Task.FromResult(Requested);

        public bool IsConfigured(ArrApp app) => true;
        public bool AnyConfigured => true;
        public Task<ArrConnection> TestConnectionAsync(ArrApp app, string url, string? apiKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<ArrOptions> GetOptionsAsync(ArrApp app, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DownloadStatus> GetMovieStatusAsync(int tmdbId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DownloadStatus> GetSeriesStatusAsync(int tvdbId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> AddMovieAsync(int tmdbId, RequestOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> AddSeriesAsync(int tvdbId, SeasonChoice seasons, IReadOnlyList<int>? picked = null, RequestOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> SetUpLanguageRulesAsync(ArrApp app, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ReleaseInfo>> FindReleasesAsync(ArrApp app, int id, int? season, RequestOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> GrabReleaseAsync(ArrApp app, int id, int? season, ReleaseInfo release, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> ReplaceDownloadAsync(ArrApp app, string downloadId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> AddSeasonsAsync(int tvdbId, IReadOnlyList<int> seasons, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AddOutcome> RequestLibrarySeasonsAsync(int tvdbId, string showFolder, IReadOnlyList<int> seasons, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CancelOutcome> CancelMovieAsync(int tmdbId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<CancelOutcome> CancelSeriesAsync(int tvdbId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<QueueItem>> GetQueueAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ImportedItem>> GetImportsSinceAsync(DateTime sinceUtc, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
