using Layover.Core.Models;

namespace Layover.Core.Services;

public interface IPlaybackStateService
{
    /// <summary>The saved state, or a new unsaved one at position 0 if the item was never played.</summary>
    Task<PlaybackState> GetAsync(MediaKind kind, int mediaId);

    /// <summary>Saves the position, applying the watched rules (90% watched, under 30 s counts as not started).</summary>
    Task SaveProgressAsync(MediaKind kind, int mediaId, long positionMs, long durationMs);

    Task SetWatchedAsync(MediaKind kind, int mediaId, bool watched);

    /// <summary>Marks many items at once (a whole season) in one save.</summary>
    Task SetWatchedAsync(MediaKind kind, IReadOnlyCollection<int> mediaIds, bool watched);

    Task SaveTrackPrefsAsync(MediaKind kind, int mediaId, int? audioTrackId, int? subtitleTrackId,
                             string? externalSubtitlePath, long subtitleDelayMs);

    /// <summary>Sets a show's Skip Intro times for all its episodes; both null clears them.</summary>
    Task SetSeriesIntroAsync(int seriesId, long? startMs, long? endMs);
}
