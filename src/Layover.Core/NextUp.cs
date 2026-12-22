using Layover.Core.Services;

namespace Layover.Core;

/// <summary>Which episode of a show to play next, for the show page's main button.</summary>
public static class NextUp
{
    /// <param name="Resume">The episode was started and not finished: the button says "Resume".</param>
    /// <param name="Rewatch">Every episode is watched, so this starts the show again from the top.</param>
    public sealed record Pick(EpisodeInfo Episode, bool Resume, bool Rewatch);

    /// <summary>
    /// After the furthest watched episode: the first one that was started (resume it), otherwise the next one.
    /// Specials (season 0) are left out unless the show has nothing else. Null for a show with no episodes.
    /// </summary>
    public static Pick? For(IEnumerable<SeasonInfo> seasons)
    {
        var all = seasons.ToList();
        var regular = Ordered(all.Where(s => s.SeasonNumber > 0));
        var episodes = regular.Count > 0 ? regular : Ordered(all);
        if (episodes.Count == 0) return null;

        var lastWatched = episodes.FindLastIndex(e => e.IsWatched);
        for (var i = lastWatched + 1; i < episodes.Count; i++)
            if (episodes[i].Progress > 0) return new Pick(episodes[i], Resume: true, Rewatch: false);

        return lastWatched + 1 < episodes.Count
            ? new Pick(episodes[lastWatched + 1], Resume: false, Rewatch: false)
            : new Pick(episodes[0], Resume: false, Rewatch: true);
    }

    /// <summary>
    /// The episode straight after <paramref name="episodeId"/>, for auto play: the next one in order whatever has
    /// been watched, crossing into the next season. Specials only lead on to more specials. Null after the last one.
    /// </summary>
    public static EpisodeInfo? After(IEnumerable<SeasonInfo> seasons, int episodeId)
    {
        var all = seasons.ToList();
        var current = all.SelectMany(s => s.Episodes).FirstOrDefault(e => e.Id == episodeId);
        if (current is null) return null;

        var episodes = Ordered(all.Where(s => (s.SeasonNumber == 0) == (current.SeasonNumber == 0)));
        var index = episodes.FindIndex(e => e.Id == episodeId);
        return index >= 0 && index + 1 < episodes.Count ? episodes[index + 1] : null;
    }

    private static List<EpisodeInfo> Ordered(IEnumerable<SeasonInfo> seasons) =>
        seasons.OrderBy(s => s.SeasonNumber).SelectMany(s => s.Episodes.OrderBy(e => e.EpisodeNumber)).ToList();
}
