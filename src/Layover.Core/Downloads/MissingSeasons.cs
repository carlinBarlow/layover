using Layover.Core.Services;

namespace Layover.Core.Downloads;

/// <summary>A season TMDB lists that the library doesn't have all of.</summary>
/// <param name="Have">Episodes of it in the library (0 when the season isn't there at all).</param>
/// <param name="Aired">Episodes of it that have aired, so far as TMDB knows.</param>
public record MissingSeason(int Number, string Name, int Have, int Aired)
{
    public bool IsPartial => Have > 0;

    /// <summary>"Season 3 (10 episodes)", or "Season 2 (4 of 10 episodes)" when part of it is there.</summary>
    public string Label => IsPartial
        ? $"{Name} ({Have} of {Aired} episodes)"
        : $"{Name} ({Aired} episode{(Aired == 1 ? "" : "s")})";
}

/// <summary>Works out which seasons of a library show could still be downloaded.</summary>
public static class MissingSeasons
{
    /// <summary>
    /// TMDB's seasons the library has fewer episodes of than have aired, numbered seasons in order and specials
    /// last. A season with nothing aired yet is left out, since there is nothing to download.
    /// </summary>
    /// <param name="lastAired">TMDB's latest aired episode. Seasons after it have nothing out yet, and its own
    /// season only has episodes up to it. Null counts every episode TMDB lists.</param>
    public static IReadOnlyList<MissingSeason> Find(IReadOnlyList<SeasonInfo> library, IReadOnlyList<BrowseSeason> tmdb,
                                                    EpisodeRef? lastAired)
    {
        var have = library.ToDictionary(s => s.SeasonNumber, s => EpisodeCount(s.Episodes));
        var missing = new List<MissingSeason>();
        foreach (var season in tmdb)
        {
            var aired = Aired(season, lastAired);
            var owned = have.GetValueOrDefault(season.Number);
            if (aired > 0 && owned < aired) missing.Add(new MissingSeason(season.Number, season.Name, owned, aired));
        }
        return missing.OrderBy(s => s.Number == 0).ThenBy(s => s.Number).ToList();
    }

    /// <summary>Episodes in the library, counting a double episode file (S01E02-E03) as both.</summary>
    public static int EpisodeCount(IEnumerable<EpisodeInfo> episodes) =>
        episodes.SelectMany(e => Enumerable.Range(e.EpisodeNumber, Math.Max(1, (e.EpisodeNumberEnd ?? e.EpisodeNumber) - e.EpisodeNumber + 1)))
                .Distinct().Count();

    private static int Aired(BrowseSeason season, EpisodeRef? lastAired)
    {
        // Specials are listed out of order and air whenever, so TMDB's count is the best guess
        if (lastAired is null || season.Number == 0) return season.EpisodeCount;
        if (season.Number > lastAired.Season) return 0;
        if (season.Number == lastAired.Season) return Math.Min(season.EpisodeCount, lastAired.Episode);
        return season.EpisodeCount;
    }
}
