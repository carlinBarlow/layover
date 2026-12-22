using Layover.Core.Services;

namespace Layover.Core.Models;

/// <summary>
/// A list the user made ("Studio Ghibli", "For the kids"), holding movies and shows. One special collection,
/// <see cref="IsFlightQueue"/>, is the Flight Queue: an ordered list of movies and episodes to watch on a trip.
/// </summary>
public class Collection
{
    public int Id { get; set; }
    public required string Name { get; set; }

    /// <summary>The Flight Queue. There is at most one, created the first time something is queued.</summary>
    public bool IsFlightQueue { get; set; }

    public DateTime CreatedUtc { get; set; }
    public List<CollectionItem> Items { get; set; } = [];
}

/// <summary>One movie, show or episode in a collection. Unique per (CollectionId, Kind, MediaId).</summary>
public class CollectionItem
{
    public int Id { get; set; }
    public int CollectionId { get; set; }

    /// <summary>Movie or Series in a collection; Movie or Episode in the Flight Queue.</summary>
    public LibraryItemKind Kind { get; set; }

    /// <summary>The Movie, Series or Episode id, depending on <see cref="Kind"/>.</summary>
    public int MediaId { get; set; }

    /// <summary>Order in the Flight Queue (smallest first). Collections sort their own way and ignore it.</summary>
    public int Position { get; set; }

    public DateTime AddedUtc { get; set; }
}
