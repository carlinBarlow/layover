using Layover.Core.Models;

namespace Layover.Core;

/// <summary>
/// When something counts as started, finished, or worth resuming. Pure functions over <see cref="PlaybackState"/>,
/// so the rules are unit tested without a database or a player.
/// </summary>
public static class PlaybackRules
{
    /// <summary>Past this share of the runtime an item counts as watched (end credits are rarely watched).</summary>
    public const double WatchedFraction = 0.90;

    /// <summary>Stopping before this point doesn't count as starting: no resume point, no Continue Watching card.</summary>
    public const long MinimumProgressMs = 30_000;

    /// <summary>Updates <paramref name="state"/> for a position reached during playback.</summary>
    public static void ApplyProgress(PlaybackState state, long positionMs, long durationMs, DateTime nowUtc)
    {
        if (durationMs > 0) state.DurationMs = durationMs;
        state.LastPlayedUtc = nowUtc;

        if (durationMs > 0 && positionMs >= durationMs * WatchedFraction)
        {
            MarkWatched(state);
        }
        else if (positionMs < MinimumProgressMs)
        {
            // A quick peek. A watched item stays watched, so a second viewing only takes over after 30 s
            state.PositionMs = 0;
        }
        else
        {
            state.PositionMs = positionMs;
            state.IsWatched = false;   // a rewatch in progress; it becomes watched again at 90%
        }
    }

    /// <summary>Sets the watched flag by hand (or at the end of the file). Either way the resume point is cleared.</summary>
    public static void SetWatched(PlaybackState state, bool watched)
    {
        if (watched) MarkWatched(state);
        else state.IsWatched = false;
        state.PositionMs = 0;
    }

    /// <summary>Where playback should begin: the saved position, unless the user chose to start over or already finished it.</summary>
    public static long StartPosition(PlaybackState state, bool fromStart) =>
        fromStart || state.IsWatched ? 0 : state.PositionMs;

    private static void MarkWatched(PlaybackState state)
    {
        if (!state.IsWatched) state.PlayCount++;
        state.IsWatched = true;
        state.PositionMs = 0;
    }
}
