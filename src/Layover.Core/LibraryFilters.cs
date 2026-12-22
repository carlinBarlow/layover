using Layover.Core.Services;

namespace Layover.Core;

/// <summary>The Watched filter above the Movies and TV Shows grids.</summary>
public enum WatchedFilter
{
    All,
    /// <summary>Not finished: never started, or in progress.</summary>
    Unwatched,
    /// <summary>Started but not finished.</summary>
    InProgress,
    Watched,
}

/// <summary>
/// The genre, decade and watched filters for the poster grids. Pure functions over <see cref="PosterCardInfo"/>,
/// so the rules are unit tested; the grid applies them in memory.
/// </summary>
public static class LibraryFilters
{
    /// <summary>Years before this are grouped as "Before 1960".</summary>
    public const int OldestDecade = 1960;

    /// <summary>"Action, Science Fiction" gives "Action" and "Science Fiction".</summary>
    public static IEnumerable<string> GenresOf(string? genres) =>
        (genres ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every genre in the cards, alphabetical, each once.</summary>
    public static IReadOnlyList<string> AllGenres(IEnumerable<PosterCardInfo> cards) =>
        cards.SelectMany(c => GenresOf(c.Genres))
             .Distinct(StringComparer.OrdinalIgnoreCase)
             .Order(StringComparer.CurrentCultureIgnoreCase)
             .ToList();

    /// <summary>1994 gives 1990; anything before <see cref="OldestDecade"/> gives 0 ("Before 1960"); no year gives null.</summary>
    public static int? DecadeOf(int? year) => year switch
    {
        null => null,
        < OldestDecade => 0,
        _ => year / 10 * 10,
    };

    /// <summary>"1990s", or "Before 1960" for 0.</summary>
    public static string DecadeName(int decade) => decade == 0 ? $"Before {OldestDecade}" : $"{decade}s";

    /// <summary>The decades the cards cover, newest first.</summary>
    public static IReadOnlyList<int> AllDecades(IEnumerable<PosterCardInfo> cards) =>
        cards.Select(c => DecadeOf(c.Year)).OfType<int>().Distinct().OrderDescending().ToList();

    /// <param name="genre">Null for any genre.</param>
    /// <param name="decade">Null for any year; 0 for "Before 1960".</param>
    public static bool Matches(PosterCardInfo card, string? genre, int? decade, WatchedFilter watched)
    {
        if (genre is not null && !GenresOf(card.Genres).Contains(genre, StringComparer.OrdinalIgnoreCase)) return false;
        if (decade is not null && DecadeOf(card.Year) != decade) return false;
        return watched switch
        {
            WatchedFilter.Unwatched => !card.IsWatched,
            WatchedFilter.InProgress => card.IsStarted && !card.IsWatched,
            WatchedFilter.Watched => card.IsWatched,
            _ => true,
        };
    }
}
