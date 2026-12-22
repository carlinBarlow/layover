using Layover.Core.Models;

namespace Layover.Core.Services;

/// <summary>Adds, lists and removes the folders registered as Movies or TV Shows libraries.</summary>
public interface ILibraryFolderService
{
    Task<IReadOnlyList<LibraryFolderInfo>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Registers a folder. Throws <see cref="LibraryFolderException"/> with a message for the user when the
    /// folder does not exist, is already a library, or is inside (or contains) another library.
    /// </summary>
    Task<LibraryFolder> AddAsync(string path, LibraryKind kind, CancellationToken ct = default);

    /// <summary>Removes a library and every movie, show, season and episode found in it. Files on disk are not touched.</summary>
    Task RemoveAsync(int id, CancellationToken ct = default);
}

/// <param name="ItemCount">Movies in a Movies library, shows in a TV library (not counting missing ones).</param>
/// <param name="EpisodeCount">Episodes in a TV library; 0 for Movies.</param>
public record LibraryFolderInfo(
    int Id, string Path, LibraryKind Kind, bool IsAvailable, DateTime? LastScannedUtc, int ItemCount, int EpisodeCount);

/// <summary>A library folder could not be added; <see cref="Exception.Message"/> is written for the user.</summary>
public class LibraryFolderException(string message) : Exception(message);
