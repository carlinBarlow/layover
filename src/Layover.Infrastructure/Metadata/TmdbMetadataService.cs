using System.Diagnostics;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Metadata;

/// <summary>
/// Fills movies, series, seasons and episodes from TMDB and caches their images. Any failure leaves an item
/// Pending so the next run retries it; a missing match marks it NotFound; Manual matches are never redone.
/// </summary>
public sealed class TmdbMetadataService : IMetadataService
{
    private const string PosterSize = "w342", BackdropSize = "w1280", StillSize = "w300", ThumbSize = "w92";
    private const string ImageBaseUrl = "https://image.tmdb.org/t/p/";

    /// <summary>After this many failures in a row the connection is assumed gone and the run stops.</summary>
    private const int MaxConsecutiveFailures = 5;

    private readonly IDbContextFactory<LayoverDbContext> _dbFactory;
    private readonly ITmdbApi _api;
    private readonly IImageCache _images;
    private readonly ILogger<TmdbMetadataService> _log;
    private readonly int _maxConcurrency;
    private int _running;

    /// <param name="maxConcurrency">Parallel TMDB lookups. Four stays far below TMDB's rate limit. Tests use 1.</param>
    public TmdbMetadataService(IDbContextFactory<LayoverDbContext> dbFactory, ITmdbApi api, IImageCache images,
                               ILogger<TmdbMetadataService> log, int maxConcurrency = 4)
    {
        _dbFactory = dbFactory;
        _api = api;
        _images = images;
        _log = log;
        _maxConcurrency = maxConcurrency;
    }

    private enum WorkKind { Movie, Series, NewEpisodes }
    private sealed record WorkItem(WorkKind Kind, int Id, string Title);
    private enum Outcome { Matched, NotFound, Retry }

    public Task<MetadataSummary?> ProcessPendingAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default) =>
        RunAsync(FindWorkAsync, progress, ct);

    public Task<MetadataSummary?> RefreshAllAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default) =>
        RunAsync(FindEverythingAsync, progress, ct);

    /// <summary>Looks up each item <paramref name="findWork"/> returns, several at a time. One run at a time.</summary>
    private async Task<MetadataSummary?> RunAsync(Func<CancellationToken, Task<List<WorkItem>>> findWork,
                                                  IProgress<ScanProgress>? progress, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) return null;
        try
        {
            if (!_api.IsConfigured)
            {
                _log.LogInformation("No TMDB API key, skipping metadata");
                return null;
            }

            var work = await findWork(ct);
            if (work.Count == 0) return new MetadataSummary(0, 0, 0, 0, TimeSpan.Zero);

            // Only touch the network when there is something to do, so an offline start costs nothing
            if (!await _api.TestConnectionAsync(ct))
            {
                _log.LogInformation("TMDB not reachable, {Count} items left for later", work.Count);
                return null;
            }

            var watch = Stopwatch.StartNew();
            int matched = 0, notFound = 0, failed = 0, episodes = 0, done = 0, failuresInARow = 0;
            progress?.Report(new ScanProgress("Fetching details", 0, work.Count, null));

            var options = new ParallelOptions { MaxDegreeOfParallelism = _maxConcurrency, CancellationToken = ct };
            await Parallel.ForEachAsync(work, options, async (item, token) =>
            {
                if (Volatile.Read(ref failuresInARow) >= MaxConsecutiveFailures) return;
                try
                {
                    var (outcome, episodeCount) = item.Kind == WorkKind.Movie
                        ? (await UpdateMovieAsync(item.Id, null, token), 0)
                        : await UpdateSeriesAsync(item.Id, null, episodesOnly: item.Kind == WorkKind.NewEpisodes, token);

                    Interlocked.Add(ref episodes, episodeCount);
                    if (outcome == Outcome.Retry) Interlocked.Increment(ref failed);
                    else if (item.Kind != WorkKind.NewEpisodes)
                        Interlocked.Increment(ref outcome == Outcome.Matched ? ref matched : ref notFound);
                    Interlocked.Exchange(ref failuresInARow, 0);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    _log.LogWarning("Metadata lookup failed for {Title}: {Reason}", item.Title, ex.Message);
                    Interlocked.Increment(ref failed);
                    Interlocked.Increment(ref failuresInARow);
                }
                progress?.Report(new ScanProgress("Fetching details", Interlocked.Increment(ref done), work.Count, item.Title));
            });

            if (failuresInARow >= MaxConsecutiveFailures)
                _log.LogWarning("Stopped fetching metadata after {Count} failures in a row", MaxConsecutiveFailures);

            var summary = new MetadataSummary(matched, notFound, failed, episodes, watch.Elapsed);
            _log.LogInformation(
                "Metadata finished in {Seconds:0.0}s: {Matched} matched, {NotFound} not found, {Failed} left for retry, {Episodes} episodes updated",
                summary.Duration.TotalSeconds, matched, notFound, failed, episodes);
            return summary;
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    public async Task<IReadOnlyList<MatchCandidate>> SearchAsync(LibraryKind kind, string query, int? year, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var results = kind == LibraryKind.Movies
            ? await _api.SearchMoviesAsync(query.Trim(), year, ct)
            : await _api.SearchTvAsync(query.Trim(), year, ct);
        return results
            .Select(r => new MatchCandidate(r.Id, r.Title, r.Year, r.Overview,
                                           r.PosterPath is null ? null : ImageBaseUrl + ThumbSize + r.PosterPath))
            .ToList();
    }

    public async Task ApplyMatchAsync(LibraryKind kind, int itemId, int tmdbId, CancellationToken ct = default)
    {
        var outcome = kind == LibraryKind.Movies
            ? await UpdateMovieAsync(itemId, tmdbId, ct)
            : (await UpdateSeriesAsync(itemId, tmdbId, episodesOnly: false, ct)).Outcome;
        if (outcome == Outcome.NotFound)
            throw new InvalidOperationException($"TMDB has no {(kind == LibraryKind.Movies ? "movie" : "show")} with id {tmdbId}.");
    }

    public async Task<bool> RefreshAsync(LibraryKind kind, int itemId, CancellationToken ct = default)
    {
        if (!_api.IsConfigured)
            throw new InvalidOperationException("There is no TMDB API key, so details can't be fetched.");
        if (!await _api.TestConnectionAsync(ct))
            throw new InvalidOperationException("TMDB can't be reached right now. Try again when you're online.");

        var outcome = kind == LibraryKind.Movies
            ? await UpdateMovieAsync(itemId, null, ct)
            : (await UpdateSeriesAsync(itemId, null, episodesOnly: false, ct)).Outcome;
        return outcome != Outcome.NotFound;
    }

    public Task<bool> TestConnectionAsync(CancellationToken ct = default) => _api.TestConnectionAsync(ct);

    public Task<TmdbConnection> CheckConnectionAsync(string? apiKeyToTry = null, CancellationToken ct = default) =>
        _api.CheckConnectionAsync(apiKeyToTry, ct);

    // ------------------------------------------------------------------ work list

    private async Task<List<WorkItem>> FindWorkAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var movies = await db.Movies
            .Where(m => m.MetadataStatus == MetadataStatus.Pending && !m.IsMissing)
            .Select(m => new WorkItem(WorkKind.Movie, m.Id, m.Title))
            .ToListAsync(ct);

        var series = await db.Series
            .Where(s => s.MetadataStatus == MetadataStatus.Pending && !s.IsMissing)
            .Select(s => new WorkItem(WorkKind.Series, s.Id, s.Title))
            .ToListAsync(ct);

        // Matched shows that gained episodes since (a new season copied in, say)
        var newEpisodes = await db.Series
            .Where(s => (s.MetadataStatus == MetadataStatus.Matched || s.MetadataStatus == MetadataStatus.Manual)
                        && s.TmdbId != null && !s.IsMissing
                        && db.Episodes.Any(e => e.SeriesId == s.Id && !e.IsMissing && e.Title == null))
            .Select(s => new WorkItem(WorkKind.NewEpisodes, s.Id, s.Title))
            .ToListAsync(ct);

        return [.. movies, .. series, .. newEpisodes];
    }

    // Every movie and show still on disk. Each keeps its status rules: a Manual match stays Manual, and an
    // item without a TMDB id (Not found) is searched for again.
    private async Task<List<WorkItem>> FindEverythingAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var movies = await db.Movies.Where(m => !m.IsMissing)
            .OrderBy(m => m.SortTitle).Select(m => new WorkItem(WorkKind.Movie, m.Id, m.Title)).ToListAsync(ct);
        var series = await db.Series.Where(s => !s.IsMissing)
            .OrderBy(s => s.SortTitle).Select(s => new WorkItem(WorkKind.Series, s.Id, s.Title)).ToListAsync(ct);
        return [.. movies, .. series];
    }

    // ------------------------------------------------------------------ movies

    /// <param name="manualTmdbId">Set by Fix Match: use this id and mark the movie Manual.</param>
    private async Task<Outcome> UpdateMovieAsync(int movieId, int? manualTmdbId, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var movie = await db.Movies.Include(m => m.LibraryFolder).FirstAsync(m => m.Id == movieId, ct);

        var localPoster = LocalArtwork.FindMoviePoster(movie.FilePath, movie.LibraryFolder.Path);
        var localBackdrop = LocalArtwork.FindMovieBackdrop(movie.FilePath, movie.LibraryFolder.Path);

        var tmdbId = manualTmdbId ?? movie.TmdbId ?? await FindMovieIdAsync(movie.Title, movie.Year, ct);
        var details = tmdbId is { } id ? await _api.GetMovieAsync(id, ct) : null;
        if (details is null)
        {
            if (manualTmdbId is not null) return Outcome.NotFound;   // leave the movie as it was
            movie.PosterPath ??= localPoster;
            movie.BackdropPath ??= localBackdrop;
            movie.MetadataStatus = MetadataStatus.NotFound;
            await db.SaveChangesAsync(ct);
            return Outcome.NotFound;
        }

        movie.TmdbId = details.Id;
        movie.Title = details.Title.Length > 0 ? details.Title : movie.Title;
        movie.SortTitle = TitleHelper.MakeSortTitle(movie.Title);
        movie.OriginalTitle = details.OriginalTitle != movie.Title ? details.OriginalTitle : null;
        movie.Year = details.Year ?? movie.Year;
        movie.Overview = details.Overview;
        movie.Tagline = details.Tagline;
        movie.RuntimeMinutes = details.RuntimeMinutes;
        movie.Genres = details.Genres.Count > 0 ? string.Join(", ", details.Genres) : null;
        movie.CommunityRating = details.Rating;
        movie.ContentRating = details.Certification;

        var track = new DownloadTracker();
        movie.PosterPath = localPoster ?? await DownloadAsync(details.PosterPath, PosterSize, "movie", details.Id, "poster", track, ct);
        movie.BackdropPath = localBackdrop ?? await DownloadAsync(details.BackdropPath, BackdropSize, "movie", details.Id, "backdrop", track, ct);

        movie.MetadataStatus = manualTmdbId is not null || movie.MetadataStatus == MetadataStatus.Manual ? MetadataStatus.Manual
                             : track.Complete ? MetadataStatus.Matched
                             : MetadataStatus.Pending;   // an image failed: try again next time
        await db.SaveChangesAsync(ct);
        return track.Complete || manualTmdbId is not null ? Outcome.Matched : Outcome.Retry;
    }

    private async Task<int?> FindMovieIdAsync(string title, int? year, CancellationToken ct)
    {
        var best = TmdbMatcher.PickBest(await _api.SearchMoviesAsync(title, year, ct), title, year);
        // The year filter is strict on TMDB's side; a release a year off only shows up without it
        if (best is null && year is not null)
            best = TmdbMatcher.PickBest(await _api.SearchMoviesAsync(title, null, ct), title, year);
        return best?.Id;
    }

    // ------------------------------------------------------------------ series

    /// <param name="episodesOnly">The show is already matched; only fetch seasons with episodes that have no details yet.</param>
    private async Task<(Outcome Outcome, int Episodes)> UpdateSeriesAsync(int seriesId, int? manualTmdbId, bool episodesOnly, CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var series = await db.Series
            .Include(s => s.Seasons).ThenInclude(s => s.Episodes)
            .AsSplitQuery()
            .FirstAsync(s => s.Id == seriesId, ct);

        var track = new DownloadTracker();
        int tmdbId;

        if (episodesOnly)
        {
            tmdbId = series.TmdbId!.Value;
        }
        else
        {
            var localPoster = LocalArtwork.FindSeriesPoster(series.FolderPath);
            var localBackdrop = LocalArtwork.FindSeriesBackdrop(series.FolderPath);

            var id = manualTmdbId ?? series.TmdbId ?? await FindTvIdAsync(series.Title, series.Year, ct);
            var details = id is { } i ? await _api.GetShowAsync(i, ct) : null;
            if (details is null)
            {
                if (manualTmdbId is not null) return (Outcome.NotFound, 0);
                series.PosterPath ??= localPoster;
                series.BackdropPath ??= localBackdrop;
                series.MetadataStatus = MetadataStatus.NotFound;
                await db.SaveChangesAsync(ct);
                return (Outcome.NotFound, 0);
            }

            tmdbId = details.Id;
            series.TmdbId = details.Id;
            series.Title = details.Name.Length > 0 ? details.Name : series.Title;
            series.SortTitle = TitleHelper.MakeSortTitle(series.Title);
            series.Year = details.Year ?? series.Year;
            series.Overview = details.Overview;
            series.Genres = details.Genres.Count > 0 ? string.Join(", ", details.Genres) : null;
            series.CommunityRating = details.Rating;
            series.ContentRating = details.ContentRating;
            series.PosterPath = localPoster ?? await DownloadAsync(details.PosterPath, PosterSize, "tv", tmdbId, "poster", track, ct);
            series.BackdropPath = localBackdrop ?? await DownloadAsync(details.BackdropPath, BackdropSize, "tv", tmdbId, "backdrop", track, ct);
        }

        var episodesUpdated = 0;
        foreach (var season in series.Seasons.OrderBy(s => s.SeasonNumber))
        {
            if (episodesOnly && !season.Episodes.Any(e => !e.IsMissing && e.Title is null)) continue;

            var seasonDetails = await _api.GetSeasonAsync(tmdbId, season.SeasonNumber, ct);
            if (seasonDetails is null) continue;   // TMDB doesn't know this season; the files still play

            season.Name = seasonDetails.Name ?? season.Name;
            season.Overview = seasonDetails.Overview;
            season.PosterPath = await DownloadAsync(seasonDetails.PosterPath, PosterSize, "tv", tmdbId,
                                                    $"season-{season.SeasonNumber:00}", track, ct) ?? season.PosterPath;

            foreach (var episode in season.Episodes)
            {
                if (episodesOnly && episode.Title is not null) continue;   // already has its details

                var last = episode.EpisodeNumberEnd ?? episode.EpisodeNumber;
                var parts = seasonDetails.Episodes
                    .Where(e => e.EpisodeNumber >= episode.EpisodeNumber && e.EpisodeNumber <= last)
                    .OrderBy(e => e.EpisodeNumber)
                    .ToList();
                if (parts.Count == 0) continue;

                // A double episode file shows both titles: "Pilot / Cat's in the Bag..."
                var names = parts.Select(p => p.Name).OfType<string>().Distinct().ToList();
                episode.Title = names.Count > 0 ? string.Join(" / ", names) : $"Episode {episode.EpisodeNumber}";
                episode.Overview = parts.Select(p => p.Overview).FirstOrDefault(o => o is not null);
                episode.AirDate = parts[0].AirDate;
                episode.RuntimeMinutes = parts.Any(p => p.RuntimeMinutes is not null) ? parts.Sum(p => p.RuntimeMinutes ?? 0) : null;

                var still = parts.Select(p => p.StillPath).FirstOrDefault(s => s is not null);
                episode.StillPath = await DownloadAsync(still, StillSize, "tv", tmdbId,
                                                        $"s{season.SeasonNumber:00}e{episode.EpisodeNumber:00}", track, ct) ?? episode.StillPath;
                episodesUpdated++;
            }
        }

        if (!episodesOnly)
            series.MetadataStatus = manualTmdbId is not null || series.MetadataStatus == MetadataStatus.Manual ? MetadataStatus.Manual
                                  : track.Complete ? MetadataStatus.Matched
                                  : MetadataStatus.Pending;
        await db.SaveChangesAsync(ct);
        return (track.Complete || manualTmdbId is not null ? Outcome.Matched : Outcome.Retry, episodesUpdated);
    }

    private async Task<int?> FindTvIdAsync(string title, int? year, CancellationToken ct)
    {
        var best = TmdbMatcher.PickBest(await _api.SearchTvAsync(title, year, ct), title, year);
        if (best is null && year is not null)
            best = TmdbMatcher.PickBest(await _api.SearchTvAsync(title, null, ct), title, year);
        return best?.Id;
    }

    // ------------------------------------------------------------------ images

    /// <summary>Records whether every image TMDB offered was actually downloaded.</summary>
    private sealed class DownloadTracker
    {
        public bool Complete { get; set; } = true;
    }

    /// <summary>Downloads an image; marks <paramref name="track"/> incomplete if TMDB has one but it couldn't be fetched.</summary>
    private async Task<string?> DownloadAsync(string? tmdbPath, string size, string category, int tmdbId, string fileName,
                                              DownloadTracker track, CancellationToken ct)
    {
        if (tmdbPath is null) return null;
        var file = await _images.GetOrDownloadAsync(tmdbPath, size, category, tmdbId, fileName, ct);
        if (file is null) track.Complete = false;
        return file;
    }
}