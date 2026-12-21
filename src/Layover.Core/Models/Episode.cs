namespace Layover.Core.Models;

public class Episode
{
    public int Id { get; set; }

    /// <summary>Denormalised from the season so "all episodes of a show" needs no join.</summary>
    public int SeriesId { get; set; }
    public int SeasonId { get; set; }
    public Season Season { get; set; } = null!;

    public int SeasonNumber { get; set; }
    public int EpisodeNumber { get; set; }

    /// <summary>Last episode in a multi episode file ("S01E01-E02" gives 2), otherwise null.</summary>
    public int? EpisodeNumberEnd { get; set; }

    // Metadata
    public string? Title { get; set; }
    public string? Overview { get; set; }
    public DateOnly? AirDate { get; set; }
    public int? RuntimeMinutes { get; set; }
    public string? StillPath { get; set; }       // local cached file

    // File
    public required string FilePath { get; set; }
    public long FileSize { get; set; }
    public DateTime FileModifiedUtc { get; set; }

    public DateTime DateAddedUtc { get; set; }
    public bool IsMissing { get; set; }
}
