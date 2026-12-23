using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Library;

public sealed class RenameService(IDbContextFactory<LayoverDbContext> dbFactory, ILogger<RenameService> log) : IRenameService
{
    public async Task<IReadOnlyList<RenameSuggestion>> GetSuggestionsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var movies = await db.Movies.AsNoTracking()
            .Where(m => !m.IsMissing && m.LibraryFolder.IsAvailable)
            .Select(m => new { m.Id, m.FilePath, m.Title, m.Year, Root = m.LibraryFolder.Path })
            .ToListAsync(ct);
        var episodes = await db.Episodes.AsNoTracking()
            .Where(e => !e.IsMissing)
            .Join(db.Series, e => e.SeriesId, s => s.Id, (e, s) => new
            {
                e.Id, e.FilePath, e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd, Show = s.Title,
                Root = s.LibraryFolder.Path, s.LibraryFolder.IsAvailable,
            })
            .Where(e => e.IsAvailable)
            .ToListAsync(ct);

        return await Task.Run(() =>
        {
            var folders = new Dictionary<string, FolderListing>(StringComparer.OrdinalIgnoreCase);
            var result = new List<RenameSuggestion>();
            foreach (var m in movies)
            {
                if (List(folders, m.FilePath) is not { } folder) continue;
                if (Renaming.ForMovie(m.Id, m.FilePath, m.Root, m.Title, m.Year, folder.Files, folder.Videos) is { } s) result.Add(s);
            }
            foreach (var e in episodes)
            {
                if (List(folders, e.FilePath) is not { } folder) continue;
                if (Renaming.ForEpisode(e.Id, e.FilePath, e.Root, e.Show, e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd,
                                        folder.Files) is { } s) result.Add(s);
            }
            return (IReadOnlyList<RenameSuggestion>)result
                .Select(s => s with { IsBlocked = IsBlocked(s) })
                .OrderBy(s => s.Kind).ThenBy(s => s.OldDisplay, StringComparer.CurrentCultureIgnoreCase).ToList();
        }, ct);
    }

    // Another file or folder already has the name (two copies of one movie, say)
    private static bool IsBlocked(RenameSuggestion s) =>
        s.FolderMove is { } f ? Directory.Exists(f.To) && !SameIgnoringCase(f.From, f.To) : Taken(s.Video.From, s.Video.To);

    private sealed record FolderListing(IReadOnlyList<string> Files, int Videos);

    // Each folder is read once, however many episodes are in it. Null when the file has gone.
    private FolderListing? List(Dictionary<string, FolderListing> cache, string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (dir is null || !File.Exists(filePath)) return null;
        if (cache.TryGetValue(dir, out var listing)) return listing;
        try
        {
            var files = new DirectoryInfo(dir).GetFiles();
            listing = new FolderListing(files.Select(f => f.FullName).ToList(), files.Count(FileFilters.IsVideo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogInformation(ex, "Couldn't read {Folder} for rename suggestions", dir);
            listing = new FolderListing([], 0);
        }
        return cache[dir] = listing;
    }

    public async Task<RenameResult> ApplyAsync(IReadOnlyList<RenameSuggestion> renames, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var renamed = 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        foreach (var rename in renames)
        {
            ct.ThrowIfCancellationRequested();
            Dictionary<string, string> moved;
            try
            {
                moved = await Task.Run(() => Move(rename), ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RenameException)
            {
                log.LogWarning(ex, "Renaming {From} failed", rename.Video.From);
                problems.Add($"{Path.GetFileName(rename.Video.From)}: {ex.Message}");
                continue;
            }

            // Point the library at the new path straight away, so a scan starting now finds the title where it
            // expects it. The record (and so watch history, collections and previews) stays the same.
            if (rename.Kind == MediaKind.Movie)
                await db.Movies.Where(m => m.Id == rename.Id).ExecuteUpdateAsync(u => u.SetProperty(m => m.FilePath, rename.NewPath), ct);
            else
                await db.Episodes.Where(e => e.Id == rename.Id).ExecuteUpdateAsync(u => u.SetProperty(e => e.FilePath, rename.NewPath), ct);

            // A subtitle loaded by hand that moved with it
            var state = await db.PlaybackStates.FirstOrDefaultAsync(p => p.Kind == rename.Kind && p.MediaId == rename.Id, ct);
            if (state?.ExternalSubtitlePath is { } sub && moved.TryGetValue(sub, out var newSub))
            {
                state.ExternalSubtitlePath = newSub;
                await db.SaveChangesAsync(ct);
            }
            renamed++;
        }
        log.LogInformation("Renamed {Count} titles, {Problems} problems", renamed, problems.Count);
        return new RenameResult(renamed, problems);
    }

    private sealed class RenameException(string message) : Exception(message);

    /// <summary>Does the moves for one title. Returns old path to new path for every file that moved.</summary>
    private static Dictionary<string, string> Move(RenameSuggestion rename)
    {
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(rename.Video.From)) throw new RenameException("the file isn't there any more");

        // Check everything first, so a clash doesn't leave a title half renamed
        if (rename.FolderMove is { } folder && Directory.Exists(folder.To) && !SameIgnoringCase(folder.From, folder.To))
            throw new RenameException($"a folder named \"{Path.GetFileName(folder.To)}\" already exists");
        if (rename.FolderMove is null && Taken(rename.Video.From, rename.Video.To))
            throw new RenameException($"a file named \"{Path.GetFileName(rename.Video.To)}\" already exists");

        if (rename.FolderMove is { } f)
        {
            MoveFolder(f.From, f.To);
            foreach (var file in Directory.EnumerateFiles(f.To, "*", SearchOption.AllDirectories))
                moved[Path.Combine(f.From, Path.GetRelativePath(f.To, file))] = file;
        }

        var video = rename.AfterFolderMove(rename.Video.From);
        Directory.CreateDirectory(Path.GetDirectoryName(rename.Video.To)!);
        if (!string.Equals(video, rename.Video.To, StringComparison.Ordinal))
        {
            if (Taken(video, rename.Video.To)) throw new RenameException($"a file named \"{Path.GetFileName(rename.Video.To)}\" already exists");
            File.Move(video, rename.Video.To);
        }
        moved[rename.Video.From] = rename.Video.To;

        foreach (var companion in rename.Companions)
        {
            var from = rename.AfterFolderMove(companion.From);
            // A companion that clashes stays as it is; the video has already moved, which is what matters
            if (!File.Exists(from) || Taken(from, companion.To)) continue;
            File.Move(from, companion.To);
            moved[companion.From] = companion.To;
        }
        return moved;
    }

    // Windows can't move a folder onto its own name in different case directly, so go through a temporary name
    private static void MoveFolder(string from, string to)
    {
        if (SameIgnoringCase(from, to))
        {
            var temp = to + ".renaming";
            Directory.Move(from, temp);
            Directory.Move(temp, to);
        }
        else Directory.Move(from, to);
    }

    // The target exists and isn't just this file under a different case
    private static bool Taken(string from, string to) => File.Exists(to) && !SameIgnoringCase(from, to);

    private static bool SameIgnoringCase(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
