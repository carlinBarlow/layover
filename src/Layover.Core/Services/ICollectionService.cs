namespace Layover.Core.Services;

/// <summary>
/// Changes to collections and the Flight Queue. Reading them for display is in <see cref="ILibraryReader"/>.
/// Watched items leave the Flight Queue by themselves (see <see cref="IPlaybackStateService"/>).
/// </summary>
public interface ICollectionService
{
    /// <summary>Creates a collection. Returns its id. Names are trimmed; an empty name is refused.</summary>
    Task<int> CreateAsync(string name);

    Task RenameAsync(int collectionId, string name);

    /// <summary>Deletes a collection (never the Flight Queue). The movies and shows in it are untouched.</summary>
    Task DeleteAsync(int collectionId);

    /// <summary>Every collection, for the "Add to collection" dialog: id, name, and whether it holds this item.</summary>
    Task<IReadOnlyList<CollectionChoice>> GetChoicesAsync(LibraryItemKind kind, int mediaId);

    /// <summary>Puts the movie or show in exactly these collections, adding and removing as needed.</summary>
    Task SetMembershipAsync(LibraryItemKind kind, int mediaId, IReadOnlyCollection<int> collectionIds);

    /// <summary>Removes one movie or show from one collection.</summary>
    Task RemoveAsync(int collectionId, LibraryItemKind kind, int mediaId);

    /// <summary>Adds movies or episodes to the end of the Flight Queue, in the order given. Returns how many were
    /// new (items already queued keep their place).</summary>
    Task<int> AddToFlightQueueAsync(LibraryItemKind kind, IReadOnlyList<int> mediaIds);

    Task RemoveFromFlightQueueAsync(LibraryItemKind kind, int mediaId);

    /// <summary>Moves an item up (negative) or down (positive) the queue by this many places.</summary>
    Task MoveInFlightQueueAsync(LibraryItemKind kind, int mediaId, int places);

    Task ClearFlightQueueAsync();
}

public record CollectionChoice(int Id, string Name, bool Contains);
