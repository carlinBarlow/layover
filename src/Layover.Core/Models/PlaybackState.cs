namespace Layover.Core.Models;

/// <summary>Watch progress and track choices for one movie or episode. Unique per (Kind, MediaId).</summary>
public class PlaybackState
{
    public int Id { get; set; }
    public MediaKind Kind { get; set; }

    /// <summary>The Movie.Id or Episode.Id, depending on <see cref="Kind"/>.</summary>
    public int MediaId { get; set; }

    public long PositionMs { get; set; }
    public long DurationMs { get; set; }
    public bool IsWatched { get; set; }
    public int PlayCount { get; set; }
    public DateTime? LastPlayedUtc { get; set; }

    // Remembered per item
    public int? AudioTrackId { get; set; }
    public int? SubtitleTrackId { get; set; }    // -1 means subtitles off
    public string? ExternalSubtitlePath { get; set; }
    public long SubtitleDelayMs { get; set; }

    /// <summary>0..1 for progress bars; 0 when nothing is saved.</summary>
    public double Progress => DurationMs > 0 ? Math.Clamp((double)PositionMs / DurationMs, 0, 1) : 0;
}
