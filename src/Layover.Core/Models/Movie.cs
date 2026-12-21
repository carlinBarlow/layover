namespace Layover.Core.Models;

public class Movie
{
    public int Id { get; set; }
    public int LibraryFolderId { get; set; }
    public LibraryFolder LibraryFolder { get; set; } = null!;

    // File
    public required string FilePath { get; set; }
    public long FileSize { get; set; }
    public DateTime FileModifiedUtc { get; set; }

    // Metadata
    public required string Title { get; set; }
    public string SortTitle { get; set; } = "";
    public string? OriginalTitle { get; set; }
    public int? Year { get; set; }
    public int? TmdbId { get; set; }
    public string? Overview { get; set; }
    public string? Tagline { get; set; }
    public int? RuntimeMinutes { get; set; }
    public string? Genres { get; set; }          // "Action, Drama"
    public double? CommunityRating { get; set; }
    public string? ContentRating { get; set; }   // "PG-13"

    // Local cached image files (not URLs)
    public string? PosterPath { get; set; }
    public string? BackdropPath { get; set; }

    // Filled lazily from the file itself on first detail page visit
    public string? VideoInfo { get; set; }       // "1080p HEVC"
    public string? AudioInfo { get; set; }       // "DTS 5.1"

    public DateTime DateAddedUtc { get; set; }
    public MetadataStatus MetadataStatus { get; set; }

    /// <summary>The file was not found at the last scan. Rows are never hard deleted, so watch history survives.</summary>
    public bool IsMissing { get; set; }
}
