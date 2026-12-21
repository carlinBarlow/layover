namespace Layover.Core.Models;

/// <summary>What a library folder contains, and which kind of item a TMDB lookup is for.</summary>
public enum LibraryKind { Movies, TvShows }

/// <summary>The kind of playable item a <see cref="PlaybackState"/> belongs to.</summary>
public enum MediaKind { Movie, Episode }

public enum MetadataStatus
{
    /// <summary>Found by a scan, not yet looked up on TMDB (or the lookup failed and will be retried).</summary>
    Pending,
    /// <summary>Matched automatically.</summary>
    Matched,
    /// <summary>TMDB had no result; shown with its parsed title and a placeholder poster.</summary>
    NotFound,
    /// <summary>Picked by hand in Fix Match; never re-matched automatically.</summary>
    Manual
}
