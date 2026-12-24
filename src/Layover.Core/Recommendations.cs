using Layover.Core.Services;

namespace Layover.Core;

/// <summary>
/// What the library says about one matched movie or show, for working out taste. Read by
/// <see cref="ILibraryReader.GetTasteFactsAsync"/>; turned into weights by <see cref="TasteSeeds.Pick"/>.
/// </summary>
/// <param name="AddedUtc">When it was added; for a show, when its newest episode was.</param>
/// <param name="LastPlayedUtc">When it (or any of its episodes) was last played; null if never.</param>
/// <param name="Watched">Movies: marked watched.</param>
/// <param name="Progress">Movies: how far through, 0 to 1.</param>
/// <param name="Episodes">Shows: episodes on disk.</param>
/// <param name="WatchedEpisodes">Shows: of those, how many are watched.</param>
/// <param name="Started">Shows: any episode watched or part watched.</param>
public record TasteFact(BrowseKind Kind, int TmdbId, string Title, DateTime AddedUtc, DateTime? LastPlayedUtc,
                        bool Watched = false, double Progress = 0, int Episodes = 0, int WatchedEpisodes = 0, bool Started = false);

/// <summary>A title that recommendations start from, with how much it says about taste.</summary>
/// <param name="Weight">The base weight, halved for every 90 days since <paramref name="LastActivityUtc"/>.</param>
/// <param name="WasWatched">Watched or well into it, rather than only added: "Because you watched" fits.</param>
/// <param name="Finished">A movie watched to the end, or a show with watched episodes: worth a row of its own.</param>
public record TasteSeed(BrowseKind Kind, int TmdbId, string Title, double Weight, DateTime LastActivityUtc, bool WasWatched,
                        bool Finished = false);

/// <summary>Picks the titles that say most about taste.</summary>
public static class TasteSeeds
{
    /// <summary>Most seeds used; one TMDB call each, so this also caps the calls when Browse opens.</summary>
    public const int MaxSeeds = 20;

    /// <summary>Fewer than this and there's too little to go on (a new library), so no recommendations.</summary>
    public const int MinSeeds = 3;

    /// <summary>A title added this recently counts a little even before it is played.</summary>
    public static readonly TimeSpan RecentlyAdded = TimeSpan.FromDays(60);

    /// <summary>Weights halve over this long, so last month's films count more than last year's.</summary>
    public static readonly TimeSpan HalfLife = TimeSpan.FromDays(90);

    /// <summary>The strongest seeds, strongest first; empty when there are fewer than <see cref="MinSeeds"/>.</summary>
    public static IReadOnlyList<TasteSeed> Pick(IEnumerable<TasteFact> facts, DateTime nowUtc)
    {
        var seeds = facts
            .Select(f => ToSeed(f, nowUtc))
            .OfType<TasteSeed>()
            .DistinctBy(s => (s.Kind, s.TmdbId))   // the same film in two folders counts once
            .OrderByDescending(s => s.Weight).ThenByDescending(s => s.LastActivityUtc).ThenBy(s => s.TmdbId)
            .Take(MaxSeeds)
            .ToList();
        return seeds.Count < MinSeeds ? [] : seeds;
    }

    /// <summary>The weight before recency: 3 watched, 2 well into it, 1 recently added. Null when it says nothing.</summary>
    public static (int Weight, bool Watched)? BaseWeight(TasteFact f, DateTime nowUtc)
    {
        var recent = nowUtc - f.AddedUtc <= RecentlyAdded;
        if (f.Kind == BrowseKind.Movie)
        {
            if (f.Watched) return (3, true);
            if (f.Progress > 0.25) return (2, true);
            return recent ? (1, false) : null;
        }

        if (f.WatchedEpisodes > 0) return (f.WatchedEpisodes * 2 > f.Episodes ? 4 : 3, true);
        if (f.Started) return (2, true);
        return recent ? (1, false) : null;
    }

    private static TasteSeed? ToSeed(TasteFact f, DateTime nowUtc)
    {
        if (BaseWeight(f, nowUtc) is not { } baseWeight) return null;
        var (weight, watched) = baseWeight;
        var activity = f.LastPlayedUtc ?? f.AddedUtc;
        var days = Math.Max(0, (nowUtc - activity).TotalDays);
        return new TasteSeed(f.Kind, f.TmdbId, f.Title, weight * Math.Pow(0.5, days / HalfLife.TotalDays), activity, watched,
                             Finished: weight >= 3);
    }
}

/// <summary>A suggested title, with the seeds that led to it, strongest first.</summary>
public record Recommendation(BrowseItem Item, double Score, IReadOnlyList<TasteSeed> Because)
{
    /// <summary>"Because you watched Inception and Interstellar".</summary>
    public string Reason => RecommendationRanker.ReasonText(Because);
}

/// <summary>Merges TMDB's suggestions for each seed into one ranked list.</summary>
public static class RecommendationRanker
{
    /// <summary>Titles with fewer TMDB votes than this are left out; the long tail is noisy.</summary>
    public const int MinVotes = 50;

    public const int RowSize = 20;

    /// <summary>
    /// Each result scores its seed's weight times a position factor (1.0 for TMDB's first suggestion, falling
    /// evenly to 0.5 for the 20th), summed over seeds, so a title several favourites point to comes first.
    /// The TMDB rating only breaks ties.
    /// </summary>
    /// <param name="results">TMDB's suggestions for each seed, in TMDB's order, keyed by the seed.</param>
    /// <param name="excluded">Owned, already requested or hidden titles.</param>
    public static IReadOnlyList<Recommendation> Rank(
        IEnumerable<TasteSeed> seeds, IReadOnlyDictionary<(BrowseKind Kind, int TmdbId), IReadOnlyList<BrowseItem>> results,
        IReadOnlySet<(BrowseKind Kind, int TmdbId)> excluded, BrowseKind kind, int limit = RowSize)
    {
        var seedList = seeds.ToList();
        var seedIds = seedList.Select(s => (s.Kind, s.TmdbId)).ToHashSet();
        var found = new Dictionary<int, (BrowseItem Item, Dictionary<TasteSeed, double> From)>();

        foreach (var seed in seedList)
        {
            if (!results.TryGetValue((seed.Kind, seed.TmdbId), out var list)) continue;
            var position = 0;
            foreach (var item in list.DistinctBy(i => (i.Kind, i.TmdbId)))
            {
                var factor = PositionFactor(position++);
                if (item.Kind != kind || item.VoteCount < MinVotes || item.Title.Length == 0) continue;
                if (excluded.Contains((item.Kind, item.TmdbId)) || seedIds.Contains((item.Kind, item.TmdbId))) continue;

                if (!found.TryGetValue(item.TmdbId, out var entry)) found[item.TmdbId] = entry = (item, []);
                entry.From[seed] = entry.From.GetValueOrDefault(seed) + seed.Weight * factor;
            }
        }

        return found.Values
            .Select(e => new Recommendation(e.Item, e.From.Values.Sum(),
                e.From.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key.LastActivityUtc).Select(kv => kv.Key).ToList()))
            .OrderByDescending(r => Math.Round(r.Score, 6))
            .ThenByDescending(r => r.Item.Rating ?? 0)
            .ThenByDescending(r => r.Item.VoteCount)
            .ThenBy(r => r.Item.TmdbId)
            .Take(limit)
            .ToList();
    }

    /// <summary>1.0 for the first result, falling evenly to 0.5 for the 20th and after.</summary>
    public static double PositionFactor(int index) => 1.0 - 0.5 * Math.Min(index, RowSize - 1) / (RowSize - 1);

    /// <summary>
    /// "Because you watched A and B" naming at most two seeds. Seeds only added, never played, get "Because you
    /// added"; the wording follows the strongest seed and leaves out seeds that don't fit it.
    /// </summary>
    public static string ReasonText(IReadOnlyList<TasteSeed> because)
    {
        if (because.Count == 0) return "";
        var watched = because[0].WasWatched;
        var names = because.Where(s => s.WasWatched == watched).Take(2).Select(s => s.Title).ToList();
        return (watched ? "Because you watched " : "Because you added ") + string.Join(" and ", names);
    }

    /// <summary>
    /// Seeds for the "Because you watched X" rows: the most recently played finished seeds of the kinds shown
    /// (a film stopped part way through doesn't get a row saying it was watched).
    /// </summary>
    public static IReadOnlyList<TasteSeed> BecauseSeeds(IEnumerable<TasteSeed> seeds, Func<BrowseKind, bool> kindShown, int count = 2) =>
        seeds.Where(s => s.Finished && kindShown(s.Kind))
             .OrderByDescending(s => s.LastActivityUtc).ThenByDescending(s => s.Weight)
             .Take(count)
             .ToList();
}
