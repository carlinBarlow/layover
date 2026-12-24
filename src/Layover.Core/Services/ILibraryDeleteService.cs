using Layover.Core.Models;

namespace Layover.Core.Services;

/// <summary>
/// "Delete from library" for a movie or show: its files go to the Recycle Bin, its record, watch history,
/// collection entries and seek previews are removed, and Radarr or Sonarr is told to forget it so it isn't
/// downloaded again.
/// </summary>
public interface ILibraryDeleteService
{
    /// <summary>What a delete would remove, for the confirmation. Never changes anything.</summary>
    Task<DeletePreview> PreviewAsync(LibraryItemKind kind, int id, CancellationToken ct = default);

    /// <summary>Carries out a preview that has no <see cref="DeletePreview.Problem"/>.</summary>
    Task<DeleteResult> DeleteAsync(DeletePreview preview, CancellationToken ct = default);
}

/// <param name="Title">"Inception (2010)" or the show's name.</param>
/// <param name="Plan">What goes to the Recycle Bin; null when <see cref="Problem"/> says why nothing can.</param>
/// <param name="FileCount">Files in <see cref="DeletionPlan.Paths"/>, folders counted through.</param>
/// <param name="Problem">Why it can't be deleted (drive not connected, files already gone, unsafe folder).</param>
/// <param name="Permanent">The drive has no Recycle Bin, so the files would be deleted for good.</param>
/// <param name="TmdbId">Used to find the title in Radarr or Sonarr, along with the folder.</param>
public sealed record DeletePreview(LibraryItemKind Kind, int Id, string Title, DeletionPlan? Plan, int FileCount, long Bytes,
                                   string? Problem, bool Permanent, int? TmdbId, string Folder);

/// <param name="Deleted">False when nothing changed (the Recycle Bin step was cancelled or failed).</param>
/// <param name="Message">For the user: what happened, including any trouble with Radarr or Sonarr.</param>
public sealed record DeleteResult(bool Deleted, string Message);

/// <summary>Moves files and folders to the Windows Recycle Bin.</summary>
public interface IRecycleBin
{
    /// <summary>False for drives Windows keeps no Recycle Bin for (removable and network drives).</summary>
    bool HasRecycleBin(string path);

    /// <summary>
    /// Recycles every path in one operation. Windows asks first if anything would be deleted permanently
    /// instead. Returns false when that was declined. Throws <see cref="IOException"/> on failure, for example
    /// when a file is open in another program.
    /// </summary>
    bool Recycle(IReadOnlyList<string> paths);
}
