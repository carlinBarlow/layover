using System.Text.Json;
using System.Text.Json.Serialization;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Metadata;

/// <summary>
/// <see cref="IRecommendationService"/>: seeds from the library, one TMDB call per seed (cached for a day in
/// recommendations.json), ranked in Core, minus what is owned, requested or hidden.
/// </summary>
public sealed class RecommendationService(
    ILibraryReader reader, IDownloadService downloads, ITmdbApi tmdb, ITmdbBrowseApi browse, ISettingsService settings,
    IDbContextFactory<LayoverDbContext> dbFactory, ILogger<RecommendationService> log,
    TimeProvider? clock = null, string? cachePath = null) : IRecommendationService
{
    /// <summary>How long one seed's TMDB answer is reused.</summary>
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(24);

    /// <summary>A "Because you watched" row with fewer titles than this isn't worth a row.</summary>
    public const int MinBecauseItems = 4;

    private const int ParallelCalls = 4;

    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _cachePath = cachePath ?? AppPaths.Recommendations;

    // One fetch at a time: Browse can ask again (Retry, coming back) while a fetch is still running
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _version;

    public bool IsEnabled => settings.Current.RecommendationsEnabled;

    public int Version => Volatile.Read(ref _version);

    public async Task<RecommendationSet> GetAsync(bool movies, bool shows, CancellationToken ct = default)
    {
        if (!IsEnabled || !tmdb.IsConfigured || !(movies || shows)) return RecommendationSet.Empty;
        bool Shown(BrowseKind k) => k == BrowseKind.Movie ? movies : shows;

        var now = _clock.GetUtcNow().UtcDateTime;
        var facts = await reader.GetTasteFactsAsync(ct);
        var seeds = TasteSeeds.Pick(facts.Where(f => Shown(f.Kind)), now);
        if (seeds.Count == 0) return RecommendationSet.Empty;

        Dictionary<(BrowseKind, int), IReadOnlyList<BrowseItem>> results;
        await _gate.WaitAsync(ct);
        try { results = await ResultsAsync(seeds, now, ct); }
        finally { _gate.Release(); }

        var excluded = await ExclusionsAsync(ct);
        var because = RecommendationRanker.BecauseSeeds(seeds, Shown)
            .Select(s => new BecauseRow(s, RecommendationRanker.Rank([s], results, excluded, s.Kind)))
            .Where(r => r.Items.Count >= MinBecauseItems)
            .ToList();

        return new RecommendationSet(
            movies ? RecommendationRanker.Rank(seeds, results, excluded, BrowseKind.Movie) : [],
            shows ? RecommendationRanker.Rank(seeds, results, excluded, BrowseKind.Show) : [],
            because);
    }

    public async Task HideAsync(BrowseKind kind, int tmdbId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.HiddenRecommendations.AnyAsync(h => h.Kind == kind && h.TmdbId == tmdbId, ct)) return;
        db.HiddenRecommendations.Add(new HiddenRecommendation { Kind = kind, TmdbId = tmdbId, HiddenUtc = _clock.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Hid TMDB {Kind} {TmdbId} from recommendations", kind, tmdbId);
    }

    public async Task<int> ClearHiddenAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var count = await db.HiddenRecommendations.ExecuteDeleteAsync(ct);
        Interlocked.Increment(ref _version);
        log.LogInformation("Cleared {Count} hidden recommendation(s)", count);
        return count;
    }

    public async Task SetEnabledAsync(bool enabled)
    {
        settings.Current.RecommendationsEnabled = enabled;
        await settings.SaveAsync();
        if (!enabled)
        {
            await _gate.WaitAsync();
            try { File.Delete(_cachePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Couldn't delete the recommendations cache: {Reason}", ex.Message);
            }
            finally { _gate.Release(); }
        }
        Interlocked.Increment(ref _version);
    }

    // ------------------------------------------------------------------ TMDB and the cache

    /// <summary>Each seed's suggestions: fresh ones from the cache, the rest fetched. Seeds no longer used are pruned.</summary>
    private async Task<Dictionary<(BrowseKind, int), IReadOnlyList<BrowseItem>>> ResultsAsync(
        IReadOnlyList<TasteSeed> seeds, DateTime now, CancellationToken ct)
    {
        var language = settings.Current.MetadataLanguage;
        var cache = Load();
        if (cache.Language != language) cache = new CacheFile { Language = language };   // titles are in the old language

        var stale = seeds.Where(s => !cache.Seeds.TryGetValue(Key(s), out var e) || now - e.FetchedUtc >= CacheFor).ToList();
        var fetched = 0;
        if (stale.Count > 0)
        {
            using var slots = new SemaphoreSlim(ParallelCalls);
            var answers = await Task.WhenAll(stale.Select(async seed =>
            {
                await slots.WaitAsync(ct);
                try { return (seed, Items: await FetchAsync(seed, ct)); }
                finally { slots.Release(); }
            }));
            foreach (var (seed, items) in answers)
            {
                if (items is null) continue;   // failed: an old answer, if there is one, is better than none
                cache.Seeds[Key(seed)] = new CacheEntry { FetchedUtc = now, Items = items.ToList() };
                fetched++;
            }
        }

        var keep = seeds.Select(Key).ToHashSet();
        var pruned = cache.Seeds.Keys.Where(k => !keep.Contains(k)).ToList();
        foreach (var k in pruned) cache.Seeds.Remove(k);
        if (fetched > 0 || pruned.Count > 0) Save(cache);
        if (stale.Count > 0)
            log.LogInformation("Recommendations: asked TMDB about {Fetched} of {Stale} seed(s), {Cached} from the cache",
                               fetched, stale.Count, seeds.Count - stale.Count);

        return seeds.Where(s => cache.Seeds.ContainsKey(Key(s)))
                    .ToDictionary(s => (s.Kind, s.TmdbId), s => (IReadOnlyList<BrowseItem>)cache.Seeds[Key(s)].Items);
    }

    /// <summary>TMDB's recommendations, or its similar list when there are none (often for older or niche titles). Null on failure.</summary>
    private async Task<IReadOnlyList<BrowseItem>?> FetchAsync(TasteSeed seed, CancellationToken ct)
    {
        try
        {
            var items = await browse.GetSuggestionsAsync(seed.Kind, seed.TmdbId, similar: false, ct);
            return items.Count > 0 ? items : await browse.GetSuggestionsAsync(seed.Kind, seed.TmdbId, similar: true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogInformation("Recommendations for TMDB {Kind} {TmdbId} failed: {Reason}", seed.Kind, seed.TmdbId, ex.Message);
            return null;
        }
    }

    private async Task<IReadOnlySet<(BrowseKind, int)>> ExclusionsAsync(CancellationToken ct)
    {
        var library = await reader.GetTmdbIdsAsync(ct);
        RequestedIds requested;
        try { requested = await downloads.GetRequestedIdsAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Radarr or Sonarr not running: the badges still say "Downloading" for what's in the queue
            log.LogInformation("Couldn't read what Radarr and Sonarr already have: {Reason}", ex.Message);
            requested = RequestedIds.None;
        }

        List<(BrowseKind, int)> hidden;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            hidden = (await db.HiddenRecommendations.AsNoTracking().Select(h => new { h.Kind, h.TmdbId }).ToListAsync(ct))
                .Select(h => (h.Kind, h.TmdbId)).ToList();

        var set = new HashSet<(BrowseKind, int)>(hidden);
        set.UnionWith(library.Movies.Concat(requested.Movies).Select(id => (BrowseKind.Movie, id)));
        set.UnionWith(library.Shows.Concat(requested.Shows).Select(id => (BrowseKind.Show, id)));
        return set;
    }

    private static string Key(TasteSeed s) => $"{s.Kind}:{s.TmdbId}";

    private CacheFile Load()
    {
        try
        {
            if (!File.Exists(_cachePath)) return new CacheFile();
            using var stream = File.OpenRead(_cachePath);
            return JsonSerializer.Deserialize<CacheFile>(stream, JsonOptions) ?? new CacheFile();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            log.LogInformation("Starting a fresh recommendations cache: {Reason}", ex.Message);
            return new CacheFile();
        }
    }

    private void Save(CacheFile cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var tmp = _cachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache, JsonOptions));
            File.Move(tmp, _cachePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Couldn't save the recommendations cache: {Reason}", ex.Message);
        }
    }

    private sealed class CacheFile
    {
        public string? Language { get; set; }
        public Dictionary<string, CacheEntry> Seeds { get; set; } = [];
    }

    private sealed class CacheEntry
    {
        public DateTime FetchedUtc { get; set; }
        public List<BrowseItem> Items { get; set; } = [];
    }
}
