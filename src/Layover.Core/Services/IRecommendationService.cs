namespace Layover.Core.Services;

/// <summary>A "Because you watched Inception" row.</summary>
public record BecauseRow(TasteSeed Seed, IReadOnlyList<Recommendation> Items)
{
    public string Title => "Because you watched " + Seed.Title;
}

/// <summary>Everything the Browse page's recommendation rows show.</summary>
public record RecommendationSet(IReadOnlyList<Recommendation> Movies, IReadOnlyList<Recommendation> Shows, IReadOnlyList<BecauseRow> Because)
{
    public static readonly RecommendationSet Empty = new([], [], []);
}

/// <summary>
/// Suggestions on Browse from what is in the library and what has been watched (see <see cref="TasteSeeds"/> and
/// <see cref="RecommendationRanker"/>). TMDB's answers are cached for a day, so opening Browse again is free.
/// </summary>
public interface IRecommendationService
{
    /// <summary>The Settings switch. Off: <see cref="GetAsync"/> returns nothing and makes no calls.</summary>
    bool IsEnabled { get; }

    /// <summary>Goes up whenever something changes what would be shown (hidden list cleared, the switch flipped).</summary>
    int Version { get; }

    /// <summary>Rows for the kinds that can be downloaded. Empty with too little watched yet.</summary>
    /// <remarks>A seed whose TMDB call fails is skipped; only a cancelled call throws.</remarks>
    Task<RecommendationSet> GetAsync(bool movies, bool shows, CancellationToken ct = default);

    /// <summary>Not interested: never suggest this title again.</summary>
    Task HideAsync(BrowseKind kind, int tmdbId, CancellationToken ct = default);

    /// <summary>Brings back every title marked Not interested. Returns how many there were.</summary>
    Task<int> ClearHiddenAsync(CancellationToken ct = default);

    /// <summary>Turns recommendations on or off (and saves it). Off also deletes the cached TMDB answers.</summary>
    Task SetEnabledAsync(bool enabled);
}
