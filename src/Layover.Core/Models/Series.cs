namespace Layover.Core.Models;

public class Series
{
    public int Id { get; set; }
    public int LibraryFolderId { get; set; }
    public LibraryFolder LibraryFolder { get; set; } = null!;

    /// <summary>The show's folder, e.g. "...\TV Shows\Breaking Bad (2008)".</summary>
    public required string FolderPath { get; set; }

    // Metadata
    public required string Title { get; set; }
    public string SortTitle { get; set; } = "";
    public int? Year { get; set; }               // first air year
    public int? TmdbId { get; set; }
    public string? Overview { get; set; }
    public string? Genres { get; set; }
    public double? CommunityRating { get; set; }
    public string? ContentRating { get; set; }

    // Local cached image files
    public string? PosterPath { get; set; }
    public string? BackdropPath { get; set; }

    public DateTime DateAddedUtc { get; set; }
    public MetadataStatus MetadataStatus { get; set; }
    public bool IsMissing { get; set; }

    public List<Season> Seasons { get; set; } = [];
}
