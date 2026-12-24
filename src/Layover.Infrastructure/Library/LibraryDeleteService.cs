using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Playback;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Library;

/// <summary>
/// Delete from library. The order matters: files first (if the Recycle Bin step fails or is declined, nothing
/// else changes), then the records, then the seek previews, then Radarr or Sonarr (which can be unreachable
/// without undoing the rest).
/// </summary>
public sealed class LibraryDeleteService(IDbContextFactory<LayoverDbContext> dbFactory, IRecycleBin recycleBin, TrickplayStore trickplay,
                                         IDownloadService downloads, ILogger<LibraryDeleteService> log) : ILibraryDeleteService
{
    public async Task<DeletePreview> PreviewAsync(LibraryItemKind kind, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return kind switch
        {
            LibraryItemKind.Movie => await PreviewMovieAsync(db, id, ct),
            LibraryItemKind.Series => await PreviewSeriesAsync(db, id, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only movies and shows can be deleted"),
        };
    }

    private async Task<DeletePreview> PreviewMovieAsync(LayoverDbContext db, int id, CancellationToken ct)
    {
        var m = await db.Movies.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Title, x.Year, x.TmdbId, x.FilePath, Root = x.LibraryFolder.Path, x.LibraryFolder.IsAvailable })
            .FirstOrDefaultAsync(ct) ?? throw new InvalidOperationException("That movie is no longer in your library.");
        var title = m.Year is { } y ? $"{m.Title} ({y})" : m.Title;
        var dir = Path.GetDirectoryName(m.FilePath)!;

        DeletePreview Result(DeletionPlan? plan, string? problem = null) => Finish(LibraryItemKind.Movie, id, title, plan, problem, m.TmdbId, dir);
        if (!m.IsAvailable) return Result(null, "The drive with this movie isn't connected. Plug it in to delete it.");
        if (!File.Exists(m.FilePath)) return Result(new DeletionPlan([], false));   // already gone: only the record goes

        var prefix = dir.EndsWith(Path.DirectorySeparatorChar) ? dir : dir + Path.DirectorySeparatorChar;
        var others = await db.Movies.AnyAsync(x => x.Id != id && x.FilePath.StartsWith(prefix), ct)
                     || await db.Series.AnyAsync(s => s.FolderPath.StartsWith(prefix), ct);
        var plan = await Task.Run(() =>
        {
            var files = new DirectoryInfo(dir).GetFiles();
            return LibraryDeletion.ForMovie(m.FilePath, m.Root, files.Select(f => f.FullName).ToList(),
                                            files.Count(FileFilters.IsVideo), others);
        }, ct);
        return Result(plan);
    }

    private async Task<DeletePreview> PreviewSeriesAsync(LayoverDbContext db, int id, CancellationToken ct)
    {
        var s = await db.Series.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Title, x.TmdbId, x.FolderPath, Root = x.LibraryFolder.Path, x.LibraryFolder.IsAvailable })
            .FirstOrDefaultAsync(ct) ?? throw new InvalidOperationException("That show is no longer in your library.");

        DeletePreview Result(DeletionPlan? plan, string? problem = null) => Finish(LibraryItemKind.Series, id, s.Title, plan, problem, s.TmdbId, s.FolderPath);
        if (!s.IsAvailable) return Result(null, "The drive with this show isn't connected. Plug it in to delete it.");
        if (!Directory.Exists(s.FolderPath)) return Result(new DeletionPlan([], true));

        var prefix = s.FolderPath.EndsWith(Path.DirectorySeparatorChar) ? s.FolderPath : s.FolderPath + Path.DirectorySeparatorChar;
        var others = await db.Movies.AnyAsync(x => x.FilePath.StartsWith(prefix), ct)
                     || await db.Series.AnyAsync(x => x.Id != id && x.FolderPath.StartsWith(prefix), ct);
        var plan = LibraryDeletion.ForSeries(s.FolderPath, s.Root, others);
        return plan is null
            ? Result(null, "This show's folder holds other titles too, or is the library folder itself, so Layover won't delete it. Delete the files yourself in File Explorer.")
            : Result(plan);
    }

    private DeletePreview Finish(LibraryItemKind kind, int id, string title, DeletionPlan? plan, string? problem, int? tmdbId, string folder)
    {
        var (count, bytes) = plan is null ? (0, 0L) : Measure(plan.Paths);
        var permanent = plan is { Paths.Count: > 0 } && !recycleBin.HasRecycleBin(plan.Paths[0]);
        return new DeletePreview(kind, id, title, plan, count, bytes, problem, permanent, tmdbId, folder);
    }

    private static (int Count, long Bytes) Measure(IReadOnlyList<string> paths)
    {
        int count = 0;
        long bytes = 0;
        foreach (var path in paths)
        {
            if (File.Exists(path)) { count++; bytes += new FileInfo(path).Length; continue; }
            if (!Directory.Exists(path)) continue;
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories)) { count++; bytes += file.Length; }
        }
        return (count, bytes);
    }

    public async Task<DeleteResult> DeleteAsync(DeletePreview preview, CancellationToken ct = default)
    {
        if (preview.Problem is not null || preview.Plan is null) throw new InvalidOperationException(preview.Problem ?? "Nothing to delete.");

        // 1. Files. Windows asks first if any would be deleted for good instead of recycled.
        var paths = preview.Plan.Paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (paths.Count > 0)
        {
            try
            {
                if (!await Task.Run(() => recycleBin.Recycle(paths), ct))
                    return new DeleteResult(false, "Nothing was deleted.");
            }
            catch (IOException ex)
            {
                log.LogWarning(ex, "Recycling {Title} failed (code 0x{Code:X})", preview.Title, ex.HResult);
                return new DeleteResult(false, $"Nothing was deleted. {ex.Message}");
            }
        }

        // 2. The records, with their watch history and places in collections and the Flight Queue
        var episodeIds = await RemoveRecordsAsync(preview.Kind, preview.Id, ct);

        // 3. Seek previews
        try
        {
            if (preview.Kind == LibraryItemKind.Movie) trickplay.Delete(MediaKind.Movie, preview.Id);
            foreach (var e in episodeIds) trickplay.Delete(MediaKind.Episode, e);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogInformation(ex, "Couldn't remove seek previews for {Title}", preview.Title);   // tidied later by RemoveExcept
        }

        // 4. Radarr or Sonarr, so it isn't downloaded again
        var app = preview.Kind == LibraryItemKind.Movie ? ArrApp.Radarr : ArrApp.Sonarr;
        string arrNote = "";
        try
        {
            if (await downloads.ForgetAsync(app, preview.TmdbId, preview.Folder, ct)) arrNote = $" and removed it from {ArrRules.Name(app)}";
        }
        catch (Exception ex) when (ex is ArrException or HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Couldn't remove {Title} from {App}", preview.Title, ArrRules.Name(app));
            arrNote = $". Couldn't remove it from {ArrRules.Name(app)} ({ex.Message}), so remove it there, or it may download again";
        }

        log.LogInformation("Deleted {Kind} {Id} from the library ({Files} files, {Paths} paths recycled)",
                           preview.Kind, preview.Id, preview.FileCount, paths.Count);
        var where = paths.Count == 0 ? "" : preview.Permanent ? "" : ". The files are in the Recycle Bin";
        return new DeleteResult(true, $"Deleted {preview.Title}{arrNote}{where}.");
    }

    /// <summary>Removes the title and everything pointing at it. Returns the ids of a show's episodes.</summary>
    private async Task<IReadOnlyList<int>> RemoveRecordsAsync(LibraryItemKind kind, int id, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        List<int> episodeIds = [];
        if (kind == LibraryItemKind.Movie)
        {
            await db.PlaybackStates.Where(p => p.Kind == MediaKind.Movie && p.MediaId == id).ExecuteDeleteAsync(ct);
            await db.CollectionItems.Where(c => c.Kind == LibraryItemKind.Movie && c.MediaId == id).ExecuteDeleteAsync(ct);
            await db.Movies.Where(m => m.Id == id).ExecuteDeleteAsync(ct);
        }
        else
        {
            episodeIds = await db.Episodes.Where(e => e.SeriesId == id).Select(e => e.Id).ToListAsync(ct);
            await db.PlaybackStates.Where(p => p.Kind == MediaKind.Episode && episodeIds.Contains(p.MediaId)).ExecuteDeleteAsync(ct);
            await db.CollectionItems.Where(c => (c.Kind == LibraryItemKind.Episode && episodeIds.Contains(c.MediaId))
                                                || (c.Kind == LibraryItemKind.Series && c.MediaId == id)).ExecuteDeleteAsync(ct);
            await db.Series.Where(s => s.Id == id).ExecuteDeleteAsync(ct);   // seasons and episodes cascade
        }
        await tx.CommitAsync(ct);
        return episodeIds;
    }
}
