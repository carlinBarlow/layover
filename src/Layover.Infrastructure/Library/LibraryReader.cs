using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Library;

/// <summary>
/// <see cref="ILibraryReader"/> over EF Core. Every query is AsNoTracking and projects only the columns a page
/// needs; watch progress is joined in memory from one PlaybackStates query (it is small: one row per item played).
/// </summary>
public sealed class LibraryReader(IDbContextFactory<LayoverDbContext> dbFactory) : ILibraryReader
{
    private const int RowSize = 20;

    private sealed record State(long PositionMs, long DurationMs, bool IsWatched, DateTime? LastPlayedUtc = null)
    {
        public double Progress => DurationMs > 0 ? Math.Clamp((double)PositionMs / DurationMs, 0, 1) : 0;
    }

    // ------------------------------------------------------------------ grids

    public async Task<IReadOnlyList<PosterCardInfo>> GetMoviesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var states = await StatesAsync(db, MediaKind.Movie, ct);
        var movies = await MovieCards(db.Movies.AsNoTracking().Where(m => !m.IsMissing)).ToListAsync(ct);
        return movies.Select(m => WithState(m, states)).ToList();
    }

    public async Task<IReadOnlyList<PosterCardInfo>> GetShowsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await ShowCardsAsync(db, db.Series.AsNoTracking().Where(s => !s.IsMissing), ct);
    }

    private static async Task<List<PosterCardInfo>> ShowCardsAsync(LayoverDbContext db, IQueryable<Series> query, CancellationToken ct)
    {
        var shows = await query
            .Select(s => new { s.Id, s.Title, s.SortTitle, s.Year, s.PosterPath, s.CommunityRating, s.DateAddedUtc, s.Genres, s.LibraryFolder.IsAvailable })
            .ToListAsync(ct);
        if (shows.Count == 0) return [];
        var showIds = shows.Select(s => s.Id).ToList();

        var episodes = await db.Episodes.AsNoTracking()
            .Where(e => !e.IsMissing && showIds.Contains(e.SeriesId))
            .Select(e => new { e.Id, e.SeriesId, e.DateAddedUtc })
            .ToListAsync(ct);
        var states = await StatesAsync(db, MediaKind.Episode, ct);
        var bySeries = episodes.ToLookup(e => e.SeriesId);

        return shows.Select(s =>
        {
            var eps = bySeries[s.Id].ToList();
            var epStates = eps.Select(e => states.GetValueOrDefault(e.Id)).OfType<State>().ToList();
            // A show counts as "added" when its newest episode was, so a new season brings it back to the top
            var added = eps.Count > 0 ? eps.Max(e => e.DateAddedUtc) : s.DateAddedUtc;
            var allWatched = eps.Count > 0 && epStates.Count(st => st.IsWatched) == eps.Count;
            var started = epStates.Any(st => st.IsWatched || st.PositionMs > 0);
            var lastPlayed = epStates.Max(st => st.LastPlayedUtc);
            return new PosterCardInfo(LibraryItemKind.Series, s.Id, s.Title, s.SortTitle, s.Year, s.PosterPath,
                                      s.CommunityRating, added, !s.IsAvailable, allWatched, 0, eps.Count,
                                      s.Genres, started, lastPlayed);
        }).ToList();
    }

    // ------------------------------------------------------------------ home

    public async Task<HomeInfo> GetHomeAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var hasLibraries = await db.LibraryFolders.AnyAsync(ct);
        var movieStates = await StatesAsync(db, MediaKind.Movie, ct);

        var recentMovies = (await MovieCards(db.Movies.AsNoTracking().Where(m => !m.IsMissing)
                                               .OrderByDescending(m => m.DateAddedUtc).Take(RowSize))
                                .ToListAsync(ct))
            .Select(m => WithState(m, movieStates))
            .ToList();

        var recentEpisodes = await EpisodeCardsAsync(db,
            db.Episodes.AsNoTracking().Where(e => !e.IsMissing).OrderByDescending(e => e.DateAddedUtc).Take(RowSize), ct);

        var queue = await FlightQueueAsync(db, ct);
        return new HomeInfo(hasLibraries, await ContinueWatchingAsync(db, ct), await NextUpAsync(db, ct), recentMovies, recentEpisodes,
                            queue.Items);
    }

    /// <summary>
    /// For each show with a played or watched episode, most recently played first: the next episode after the
    /// furthest watched one (<see cref="NextUp.For"/>). Shows whose pick is a resume are in Continue Watching
    /// already, and finished shows (the pick would be a rewatch) are left out.
    /// </summary>
    private static async Task<IReadOnlyList<WideCardInfo>> NextUpAsync(LayoverDbContext db, CancellationToken ct)
    {
        var states = await db.PlaybackStates.AsNoTracking()
            .Where(p => p.Kind == MediaKind.Episode && (p.IsWatched || p.PositionMs > 0))
            .Select(p => new { p.MediaId, p.IsWatched, p.PositionMs, p.LastPlayedUtc })
            .ToDictionaryAsync(p => p.MediaId, ct);
        if (states.Count == 0) return [];

        var touchedIds = states.Keys.ToList();
        var touched = await db.Episodes.AsNoTracking()
            .Where(e => touchedIds.Contains(e.Id))
            .Select(e => new { e.Id, e.SeriesId })
            .ToListAsync(ct);

        // Marked watched by hand leaves no play time; those shows sort after the ones actually played
        var showOrder = touched.GroupBy(e => e.SeriesId)
            .Select(g => (SeriesId: g.Key, Last: g.Max(e => states[e.Id].LastPlayedUtc ?? DateTime.MinValue)))
            .OrderByDescending(x => x.Last)
            .Select(x => x.SeriesId)
            .ToList();

        var episodes = (await db.Episodes.AsNoTracking()
                .Where(e => showOrder.Contains(e.SeriesId) && !e.IsMissing)
                .Select(e => new { e.Id, e.SeriesId, e.SeasonNumber, e.EpisodeNumber })
                .ToListAsync(ct))
            .ToLookup(e => e.SeriesId);

        var picks = new List<int>();
        foreach (var seriesId in showOrder)
        {
            var seasons = episodes[seriesId].GroupBy(e => e.SeasonNumber).Select(g => new SeasonInfo(
                0, g.Key, "", null,
                g.Select(e =>
                {
                    var st = states.GetValueOrDefault(e.Id);
                    return new EpisodeInfo(e.Id, e.SeasonNumber, e.EpisodeNumber, null, null, null, null, null, null, "",
                                           st?.IsWatched ?? false, st is { IsWatched: false, PositionMs: > 0 } ? 0.5 : 0);
                }).ToList())).ToList();

            if (NextUp.For(seasons) is { Resume: false, Rewatch: false } pick) picks.Add(pick.Episode.Id);
            if (picks.Count == RowSize) break;
        }
        if (picks.Count == 0) return [];

        var cards = (await EpisodeCardsAsync(db, db.Episodes.AsNoTracking().Where(e => picks.Contains(e.Id)), ct))
            .ToDictionary(c => c.Id);
        return picks.Where(cards.ContainsKey).Select(id => cards[id]).ToList();
    }

    /// <summary>Started but not finished, most recently played first. Movies and episodes mixed.</summary>
    private static async Task<IReadOnlyList<WideCardInfo>> ContinueWatchingAsync(LayoverDbContext db, CancellationToken ct)
    {
        var started = await db.PlaybackStates.AsNoTracking()
            .Where(p => !p.IsWatched && p.PositionMs > 0)
            .OrderByDescending(p => p.LastPlayedUtc)
            .Take(RowSize * 2)   // some may point at missing files
            .Select(p => new { p.Kind, p.MediaId, p.PositionMs, p.DurationMs })
            .ToListAsync(ct);
        if (started.Count == 0) return [];

        var movieIds = started.Where(p => p.Kind == MediaKind.Movie).Select(p => p.MediaId).ToList();
        var episodeIds = started.Where(p => p.Kind == MediaKind.Episode).Select(p => p.MediaId).ToList();

        var movies = await db.Movies.AsNoTracking()
            .Where(m => movieIds.Contains(m.Id) && !m.IsMissing)
            .Select(m => new { m.Id, m.Title, Image = m.BackdropPath ?? m.PosterPath, m.LibraryFolder.IsAvailable })
            .ToDictionaryAsync(m => m.Id, ct);
        var episodes = (await EpisodeCardsAsync(db, db.Episodes.AsNoTracking().Where(e => episodeIds.Contains(e.Id) && !e.IsMissing), ct))
            .ToDictionary(e => e.Id);

        var cards = new List<WideCardInfo>();
        foreach (var p in started)
        {
            var progress = p.DurationMs > 0 ? Math.Clamp((double)p.PositionMs / p.DurationMs, 0, 1) : 0;
            if (p.Kind == MediaKind.Movie && movies.TryGetValue(p.MediaId, out var m))
                cards.Add(new WideCardInfo(LibraryItemKind.Movie, m.Id, null, m.Title, DisplayText.TimeLeft(p.PositionMs, p.DurationMs),
                                           m.Image, progress, !m.IsAvailable));
            else if (p.Kind == MediaKind.Episode && episodes.TryGetValue(p.MediaId, out var e))
                cards.Add(e with { Progress = progress });
            if (cards.Count == RowSize) break;
        }
        return cards;
    }

    /// <summary>Episode cards: show title on top, "S01E02 · Pilot" below, the still or else the show's backdrop.</summary>
    private static async Task<List<WideCardInfo>> EpisodeCardsAsync(LayoverDbContext db, IQueryable<Episode> query, CancellationToken ct)
    {
        var rows = await query
            .Select(e => new { e.Id, e.SeriesId, e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd, e.Title, e.StillPath })
            .ToListAsync(ct);
        if (rows.Count == 0) return [];

        var seriesIds = rows.Select(r => r.SeriesId).Distinct().ToList();
        var series = await db.Series.AsNoTracking()
            .Where(s => seriesIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Title, Image = s.BackdropPath ?? s.PosterPath, s.LibraryFolder.IsAvailable })
            .ToDictionaryAsync(s => s.Id, ct);
        var states = await StatesAsync(db, MediaKind.Episode, ct);

        return rows.Where(r => series.ContainsKey(r.SeriesId)).Select(r =>
        {
            var s = series[r.SeriesId];
            var code = DisplayText.EpisodeCode(r.SeasonNumber, r.EpisodeNumber, r.EpisodeNumberEnd);
            return new WideCardInfo(LibraryItemKind.Episode, r.Id, r.SeriesId, s.Title, DisplayText.JoinParts(code, r.Title),
                                    r.StillPath ?? s.Image, states.GetValueOrDefault(r.Id)?.Progress ?? 0, !s.IsAvailable);
        }).ToList();
    }

    // ------------------------------------------------------------------ detail pages

    public async Task<MovieDetailInfo?> GetMovieAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var m = await db.Movies.AsNoTracking().Include(x => x.LibraryFolder).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return null;

        var state = (await StatesAsync(db, MediaKind.Movie, ct, id)).GetValueOrDefault(id);
        return new MovieDetailInfo(
            m.Id, m.Title, m.OriginalTitle, m.Year, m.Overview, m.Tagline, m.RuntimeMinutes, m.Genres, m.CommunityRating,
            m.ContentRating, m.PosterPath, m.BackdropPath, m.FilePath, m.FileSize, m.MetadataStatus,
            !m.LibraryFolder.IsAvailable, m.IsMissing, state?.IsWatched ?? false, state?.Progress ?? 0, state?.PositionMs ?? 0,
            m.VideoInfo, m.AudioInfo);
    }

    public async Task<SeriesDetailInfo?> GetSeriesAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var s = await db.Series.AsNoTracking()
            .Include(x => x.LibraryFolder)
            .Include(x => x.Seasons).ThenInclude(x => x.Episodes)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return null;

        var episodeIds = s.Seasons.SelectMany(x => x.Episodes).Select(e => e.Id).ToList();
        var states = await StatesAsync(db, MediaKind.Episode, ct, episodeIds);

        var seasons = s.Seasons
            .OrderBy(x => x.SeasonNumber == 0 ? int.MaxValue : x.SeasonNumber)   // Specials last, like most players
            .Select(season => new SeasonInfo(
                season.Id, season.SeasonNumber,
                season.Name ?? DisplayText.SeasonName(season.SeasonNumber),
                season.PosterPath,
                season.Episodes.Where(e => !e.IsMissing).OrderBy(e => e.EpisodeNumber).Select(e =>
                {
                    var st = states.GetValueOrDefault(e.Id);
                    return new EpisodeInfo(e.Id, e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd,
                                           e.Title, e.Overview, e.AirDate, e.RuntimeMinutes,
                                           e.StillPath, e.FilePath, st?.IsWatched ?? false, st?.Progress ?? 0);
                }).ToList()))
            .Where(season => season.Episodes.Count > 0)
            .ToList();

        return new SeriesDetailInfo(s.Id, s.Title, s.Year, s.Overview, s.Genres, s.CommunityRating, s.ContentRating,
                                    s.PosterPath, s.BackdropPath, s.FolderPath, s.MetadataStatus, !s.LibraryFolder.IsAvailable, seasons,
                                    s.IntroStartMs, s.IntroEndMs, s.TmdbId);
    }

    // ------------------------------------------------------------------ player

    public async Task<PlayableInfo?> GetPlayableAsync(MediaKind kind, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (kind == MediaKind.Movie)
        {
            return await db.Movies.AsNoTracking()
                .Where(m => m.Id == id)
                .Select(m => new PlayableInfo(MediaKind.Movie, m.Id, m.FilePath, m.Title, null, !m.LibraryFolder.IsAvailable))
                .FirstOrDefaultAsync(ct);
        }

        var e = await db.Episodes.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.Id, x.SeriesId, x.FilePath, x.SeasonNumber, x.EpisodeNumber, x.EpisodeNumberEnd, x.Title })
            .FirstOrDefaultAsync(ct);
        if (e is null) return null;

        var show = await db.Series.AsNoTracking()
            .Where(s => s.Id == e.SeriesId)
            .Select(s => new { s.Title, s.LibraryFolder.IsAvailable, s.IntroStartMs, s.IntroEndMs })
            .FirstOrDefaultAsync(ct);
        if (show is null) return null;

        var code = DisplayText.EpisodeCode(e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd);
        return new PlayableInfo(MediaKind.Episode, e.Id, e.FilePath, show.Title, DisplayText.JoinParts(code, e.Title), !show.IsAvailable,
                                show.IntroStartMs, show.IntroEndMs);
    }

    public async Task<UpNextInfo?> GetEpisodeAfterAsync(int episodeId, CancellationToken ct = default)
    {
        int? seriesId;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            seriesId = await db.Episodes.AsNoTracking().Where(e => e.Id == episodeId).Select(e => (int?)e.SeriesId).FirstOrDefaultAsync(ct);
        if (seriesId is null || await GetSeriesAsync(seriesId.Value, ct) is not { } series) return null;

        if (NextUp.After(series.Seasons, episodeId) is not { } next) return null;
        var code = DisplayText.EpisodeCode(next.SeasonNumber, next.EpisodeNumber, next.EpisodeNumberEnd);
        return new UpNextInfo(next.Id, DisplayText.JoinParts(code, next.Title), next.StillPath ?? series.BackdropPath ?? series.PosterPath);
    }

    // ------------------------------------------------------------------ collections and the flight queue

    public async Task<FlightQueueInfo> GetFlightQueueAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await FlightQueueAsync(db, ct);
    }

    /// <summary>The queue in order. Items whose file has gone missing (or whose library was removed) are skipped.</summary>
    private static async Task<FlightQueueInfo> FlightQueueAsync(LayoverDbContext db, CancellationToken ct)
    {
        var items = await db.CollectionItems.AsNoTracking()
            .Where(i => db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue))
            .OrderBy(i => i.Position).ThenBy(i => i.Id)
            .Select(i => new { i.Kind, i.MediaId })
            .ToListAsync(ct);
        if (items.Count == 0) return new FlightQueueInfo([], 0);

        var movieIds = items.Where(i => i.Kind == LibraryItemKind.Movie).Select(i => i.MediaId).ToList();
        var episodeIds = items.Where(i => i.Kind == LibraryItemKind.Episode).Select(i => i.MediaId).ToList();

        var movies = await MovieWideCardsAsync(db, movieIds, ct);
        var episodes = (await EpisodeCardsAsync(db, db.Episodes.AsNoTracking().Where(e => episodeIds.Contains(e.Id) && !e.IsMissing), ct))
            .ToDictionary(e => e.Id);
        var episodeRuntimes = await db.Episodes.AsNoTracking().Where(e => episodeIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.RuntimeMinutes, ct);
        var episodeStates = await StatesAsync(db, MediaKind.Episode, ct, episodeIds);

        var cards = new List<WideCardInfo>();
        var minutes = 0;
        foreach (var i in items)
        {
            if (i.Kind == LibraryItemKind.Movie && movies.TryGetValue(i.MediaId, out var m))
            {
                cards.Add(m.Card);
                minutes += m.Minutes;
            }
            else if (i.Kind == LibraryItemKind.Episode && episodes.TryGetValue(i.MediaId, out var e))
            {
                cards.Add(e);
                minutes += MinutesLeft(episodeRuntimes.GetValueOrDefault(i.MediaId), episodeStates.GetValueOrDefault(i.MediaId));
            }
        }
        return new FlightQueueInfo(cards, minutes);
    }

    public async Task<IReadOnlyList<CollectionCardInfo>> GetCollectionsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var collections = await db.Collections.AsNoTracking()
            .Where(c => !c.IsFlightQueue)
            .OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name })
            .ToListAsync(ct);
        if (collections.Count == 0) return [];

        // Posters of what's still in the library, in the order things were added
        var items = await db.CollectionItems.AsNoTracking()
            .Where(i => db.Collections.Any(c => c.Id == i.CollectionId && !c.IsFlightQueue))
            .OrderBy(i => i.AddedUtc).ThenBy(i => i.Id)
            .Select(i => new { i.CollectionId, i.Kind, i.MediaId })
            .ToListAsync(ct);
        var movieIds = items.Where(i => i.Kind == LibraryItemKind.Movie).Select(i => i.MediaId).Distinct().ToList();
        var seriesIds = items.Where(i => i.Kind == LibraryItemKind.Series).Select(i => i.MediaId).Distinct().ToList();
        var moviePosters = await db.Movies.AsNoTracking().Where(m => movieIds.Contains(m.Id) && !m.IsMissing)
            .ToDictionaryAsync(m => m.Id, m => m.PosterPath, ct);
        var seriesPosters = await db.Series.AsNoTracking().Where(s => seriesIds.Contains(s.Id) && !s.IsMissing)
            .ToDictionaryAsync(s => s.Id, s => s.PosterPath, ct);

        // Only what's still in the library counts; one without a poster still counts as an item
        var found = new List<(int CollectionId, string? Poster)>();
        foreach (var i in items)
        {
            string? poster;
            var inLibrary = i.Kind == LibraryItemKind.Movie
                ? moviePosters.TryGetValue(i.MediaId, out poster)
                : seriesPosters.TryGetValue(i.MediaId, out poster);
            if (inLibrary) found.Add((i.CollectionId, poster));
        }
        var present = found.ToLookup(x => x.CollectionId, x => x.Poster);

        return collections.Select(c => new CollectionCardInfo(
            c.Id, c.Name, present[c.Id].Count(), present[c.Id].OfType<string>().Take(4).ToList())).ToList();
    }

    public async Task<CollectionDetailInfo?> GetCollectionAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var collection = await db.Collections.AsNoTracking().Where(c => c.Id == id && !c.IsFlightQueue)
            .Select(c => new { c.Id, c.Name }).FirstOrDefaultAsync(ct);
        if (collection is null) return null;

        var items = await db.CollectionItems.AsNoTracking().Where(i => i.CollectionId == id)
            .Select(i => new { i.Kind, i.MediaId }).ToListAsync(ct);
        var movieIds = items.Where(i => i.Kind == LibraryItemKind.Movie).Select(i => i.MediaId).ToList();
        var seriesIds = items.Where(i => i.Kind == LibraryItemKind.Series).Select(i => i.MediaId).ToList();

        var movieStates = await StatesAsync(db, MediaKind.Movie, ct, movieIds);
        var movies = (await MovieCards(db.Movies.AsNoTracking().Where(m => movieIds.Contains(m.Id) && !m.IsMissing)).ToListAsync(ct))
            .Select(m => WithState(m, movieStates));
        var shows = await ShowCardsAsync(db, db.Series.AsNoTracking().Where(s => seriesIds.Contains(s.Id) && !s.IsMissing), ct);

        return new CollectionDetailInfo(collection.Id, collection.Name, movies.Concat(shows).ToList());
    }

    // ------------------------------------------------------------------ search

    public async Task<int?> FindByTmdbIdAsync(LibraryItemKind kind, int tmdbId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return kind == LibraryItemKind.Movie
            ? await db.Movies.AsNoTracking().Where(m => m.TmdbId == tmdbId && !m.IsMissing)
                .OrderBy(m => m.Id).Select(m => (int?)m.Id).FirstOrDefaultAsync(ct)
            : await db.Series.AsNoTracking().Where(s => s.TmdbId == tmdbId && !s.IsMissing)
                .OrderBy(s => s.Id).Select(s => (int?)s.Id).FirstOrDefaultAsync(ct);
    }

    public async Task<LibraryTmdbIds> GetTmdbIdsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var movies = await db.Movies.AsNoTracking().Where(m => m.TmdbId != null && !m.IsMissing).Select(m => m.TmdbId!.Value).ToListAsync(ct);
        var shows = await db.Series.AsNoTracking().Where(s => s.TmdbId != null && !s.IsMissing).Select(s => s.TmdbId!.Value).ToListAsync(ct);
        return new LibraryTmdbIds(movies.ToHashSet(), shows.ToHashSet());
    }

    public async Task<IReadOnlyList<TasteFact>> GetTasteFactsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var facts = new List<TasteFact>();

        var movieStates = await StatesAsync(db, MediaKind.Movie, ct);
        var movies = await db.Movies.AsNoTracking().Where(m => m.TmdbId != null && !m.IsMissing)
            .Select(m => new { m.Id, TmdbId = m.TmdbId!.Value, m.Title, m.DateAddedUtc })
            .ToListAsync(ct);
        foreach (var m in movies)
        {
            var st = movieStates.GetValueOrDefault(m.Id);
            facts.Add(new TasteFact(BrowseKind.Movie, m.TmdbId, m.Title, m.DateAddedUtc, st?.LastPlayedUtc,
                                    Watched: st?.IsWatched ?? false, Progress: st?.Progress ?? 0));
        }

        var shows = await db.Series.AsNoTracking().Where(s => s.TmdbId != null && !s.IsMissing)
            .Select(s => new { s.Id, TmdbId = s.TmdbId!.Value, s.Title, s.DateAddedUtc })
            .ToListAsync(ct);
        if (shows.Count == 0) return facts;

        var showIds = shows.Select(s => s.Id).ToList();
        var episodes = (await db.Episodes.AsNoTracking()
                .Where(e => !e.IsMissing && showIds.Contains(e.SeriesId))
                .Select(e => new { e.Id, e.SeriesId, e.DateAddedUtc })
                .ToListAsync(ct))
            .ToLookup(e => e.SeriesId);
        var episodeStates = await StatesAsync(db, MediaKind.Episode, ct);

        foreach (var s in shows)
        {
            var eps = episodes[s.Id].ToList();
            var states = eps.Select(e => episodeStates.GetValueOrDefault(e.Id)).OfType<State>().ToList();
            facts.Add(new TasteFact(BrowseKind.Show, s.TmdbId, s.Title,
                                    eps.Count > 0 ? eps.Max(e => e.DateAddedUtc) : s.DateAddedUtc,
                                    states.Max(st => st.LastPlayedUtc),
                                    Episodes: eps.Count,
                                    WatchedEpisodes: states.Count(st => st.IsWatched),
                                    Started: states.Any(st => st.IsWatched || st.PositionMs > 0)));
        }
        return facts;
    }

    public async Task<IReadOnlyList<SearchEntry>> GetSearchEntriesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var movies = (await db.Movies.AsNoTracking().Where(m => !m.IsMissing)
                .Select(m => new { m.Id, m.Title, m.Year, m.PosterPath })
                .ToListAsync(ct))
            .Select(m => new SearchEntry(LibraryItemKind.Movie, m.Id, m.Title, m.Year?.ToString(), m.PosterPath));

        var shows = await db.Series.AsNoTracking().Where(s => !s.IsMissing)
            .Select(s => new { s.Id, s.Title, s.Year, s.PosterPath, s.BackdropPath })
            .ToDictionaryAsync(s => s.Id, ct);

        var episodes = await db.Episodes.AsNoTracking().Where(e => !e.IsMissing && e.Title != null)
            .Select(e => new { e.Id, e.SeriesId, e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd, e.Title, e.StillPath })
            .ToListAsync(ct);

        var entries = new List<SearchEntry>(shows.Count + episodes.Count);
        entries.AddRange(movies);
        entries.AddRange(shows.Values.Select(s => new SearchEntry(LibraryItemKind.Series, s.Id, s.Title, s.Year?.ToString(), s.PosterPath)));
        foreach (var e in episodes)
        {
            if (!shows.TryGetValue(e.SeriesId, out var show)) continue;
            var code = DisplayText.EpisodeCode(e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd);
            entries.Add(new SearchEntry(LibraryItemKind.Episode, e.Id, e.Title!, DisplayText.JoinParts(show.Title, code),
                                        e.StillPath ?? show.BackdropPath ?? show.PosterPath, e.SeriesId, e.SeasonNumber));
        }
        return entries;
    }

    // ------------------------------------------------------------------ files

    public async Task<IReadOnlyList<MediaFileInfo>> GetMediaFilesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var queued = (await db.CollectionItems.AsNoTracking()
                .Where(i => db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue))
                .Select(i => new { i.Kind, i.MediaId })
                .ToListAsync(ct))
            .Select(i => (i.Kind == LibraryItemKind.Movie ? MediaKind.Movie : MediaKind.Episode, i.MediaId))
            .ToHashSet();

        var movies = await db.Movies.AsNoTracking()
            .Where(m => !m.IsMissing)
            .Select(m => new { m.Id, m.FilePath, m.FileSize, m.FileModifiedUtc, m.DateAddedUtc, m.LibraryFolder.IsAvailable })
            .ToListAsync(ct);
        var episodes = await db.Episodes.AsNoTracking()
            .Where(e => !e.IsMissing)
            .Select(e => new { e.Id, e.FilePath, e.FileSize, e.FileModifiedUtc, e.DateAddedUtc,
                               IsAvailable = db.Series.Any(s => s.Id == e.SeriesId && s.LibraryFolder.IsAvailable) })
            .ToListAsync(ct);

        return movies.Select(m => new MediaFileInfo(MediaKind.Movie, m.Id, m.FilePath, m.FileSize, m.FileModifiedUtc,
                                                    m.DateAddedUtc, m.IsAvailable, queued.Contains((MediaKind.Movie, m.Id))))
            .Concat(episodes.Select(e => new MediaFileInfo(MediaKind.Episode, e.Id, e.FilePath, e.FileSize, e.FileModifiedUtc,
                                                           e.DateAddedUtc, e.IsAvailable, queued.Contains((MediaKind.Episode, e.Id)))))
            .ToList();
    }

    // ------------------------------------------------------------------ helpers

    private sealed record MovieRow(int Id, string Title, string SortTitle, int? Year, string? PosterPath, double? Rating,
                                   DateTime DateAddedUtc, bool IsAvailable, string? Genres);

    private static IQueryable<MovieRow> MovieCards(IQueryable<Movie> query) =>
        query.Select(m => new MovieRow(m.Id, m.Title, m.SortTitle, m.Year, m.PosterPath, m.CommunityRating, m.DateAddedUtc,
                                       m.LibraryFolder.IsAvailable, m.Genres));

    private static PosterCardInfo WithState(MovieRow m, Dictionary<int, State> states)
    {
        var st = states.GetValueOrDefault(m.Id);
        return new PosterCardInfo(LibraryItemKind.Movie, m.Id, m.Title, m.SortTitle, m.Year, m.PosterPath, m.Rating,
                                  m.DateAddedUtc, !m.IsAvailable, st?.IsWatched ?? false, st?.Progress ?? 0, 0,
                                  m.Genres, st is { PositionMs: > 0 }, st?.LastPlayedUtc);
    }

    /// <summary>Wide movie cards (backdrop, "1h 2m left" or the runtime), keyed by id.</summary>
    private static async Task<Dictionary<int, (WideCardInfo Card, int Minutes)>> MovieWideCardsAsync(
        LayoverDbContext db, IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var movies = await db.Movies.AsNoTracking()
            .Where(m => ids.Contains(m.Id) && !m.IsMissing)
            .Select(m => new { m.Id, m.Title, m.Year, m.RuntimeMinutes, Image = m.BackdropPath ?? m.PosterPath, m.LibraryFolder.IsAvailable })
            .ToListAsync(ct);
        var states = await StatesAsync(db, MediaKind.Movie, ct, ids);

        return movies.ToDictionary(m => m.Id, m =>
        {
            var st = states.GetValueOrDefault(m.Id);
            var started = st is { PositionMs: > 0, DurationMs: > 0 };
            var subtitle = started ? DisplayText.TimeLeft(st!.PositionMs, st.DurationMs)
                                   : DisplayText.JoinParts(m.Year?.ToString(), DisplayText.Runtime(m.RuntimeMinutes));
            var minutes = MinutesLeft(m.RuntimeMinutes, st);
            return (new WideCardInfo(LibraryItemKind.Movie, m.Id, null, m.Title, subtitle, m.Image, st?.Progress ?? 0, !m.IsAvailable), minutes);
        });
    }

    /// <summary>What's left to watch: from the saved position when there is one, else the runtime; 0 when unknown.</summary>
    private static int MinutesLeft(int? runtimeMinutes, State? st) =>
        st is { PositionMs: > 0, DurationMs: > 0 }
            ? (int)Math.Round((st.DurationMs - st.PositionMs) / 60_000.0)
            : runtimeMinutes ?? (st is { DurationMs: > 0 } ? (int)Math.Round(st.DurationMs / 60_000.0) : 0);

    private static Task<Dictionary<int, State>> StatesAsync(LayoverDbContext db, MediaKind kind, CancellationToken ct, int onlyId) =>
        StatesAsync(db, kind, ct, [onlyId]);

    private static async Task<Dictionary<int, State>> StatesAsync(LayoverDbContext db, MediaKind kind, CancellationToken ct,
                                                                  IReadOnlyCollection<int>? onlyIds = null)
    {
        var query = db.PlaybackStates.AsNoTracking().Where(p => p.Kind == kind);
        if (onlyIds is not null) query = query.Where(p => onlyIds.Contains(p.MediaId));
        return await query.ToDictionaryAsync(p => p.MediaId, p => new State(p.PositionMs, p.DurationMs, p.IsWatched, p.LastPlayedUtc), ct);
    }
}
