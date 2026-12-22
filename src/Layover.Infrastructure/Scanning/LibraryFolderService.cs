using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Scanning;

/// <param name="folderExists">Replaces <see cref="Directory.Exists(string)"/> in tests.</param>
public sealed class LibraryFolderService(IDbContextFactory<LayoverDbContext> dbFactory, Func<string, bool>? folderExists = null)
    : ILibraryFolderService
{
    private static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(5);
    private readonly Func<string, bool> _exists = folderExists ?? Directory.Exists;

    public async Task<AvailabilityChange> RefreshAvailabilityAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var folders = await db.LibraryFolders.ToListAsync(ct);
        List<string> connected = [], disconnected = [];

        foreach (var folder in folders)
        {
            bool reachable;
            try { reachable = await Task.Run(() => _exists(folder.Path), ct).WaitAsync(ReachTimeout, ct); }
            catch (TimeoutException) { reachable = false; }   // the check carries on in the background; next poll retries

            if (reachable == folder.IsAvailable) continue;
            folder.IsAvailable = reachable;
            (reachable ? connected : disconnected).Add(folder.Path);
        }

        if (connected.Count + disconnected.Count > 0) await db.SaveChangesAsync(ct);
        return new AvailabilityChange(connected, disconnected);
    }

    public async Task<IReadOnlyList<LibraryFolderInfo>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.LibraryFolders
            .OrderBy(f => f.Kind).ThenBy(f => f.Path)
            .Select(f => new LibraryFolderInfo(
                f.Id, f.Path, f.Kind, f.IsAvailable, f.LastScannedUtc,
                f.Kind == LibraryKind.Movies
                    ? db.Movies.Count(m => m.LibraryFolderId == f.Id && !m.IsMissing)
                    : db.Series.Count(s => s.LibraryFolderId == f.Id && !s.IsMissing),
                db.Episodes.Count(e => e.Season.Series.LibraryFolderId == f.Id && !e.IsMissing)))
            .ToListAsync(ct);
    }

    public async Task<LibraryFolder> AddAsync(string path, LibraryKind kind, CancellationToken ct = default)
    {
        var full = Normalize(path);
        if (!Directory.Exists(full))
            throw new LibraryFolderException("That folder could not be found.");

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        foreach (var existing in await db.LibraryFolders.AsNoTracking().ToListAsync(ct))
        {
            // Overlapping libraries would scan the same files twice
            if (string.Equals(existing.Path, full, StringComparison.OrdinalIgnoreCase))
                throw new LibraryFolderException("This folder is already in your library.");
            if (IsInside(full, existing.Path))
                throw new LibraryFolderException($"This folder is inside {existing.Path}, which is already a library.");
            if (IsInside(existing.Path, full))
                throw new LibraryFolderException($"This folder contains {existing.Path}, which is already a library. Remove that one first.");
        }

        var folder = new LibraryFolder { Path = full, Kind = kind, IsAvailable = true };
        db.LibraryFolders.Add(folder);
        await db.SaveChangesAsync(ct);
        return folder;
    }

    public async Task RemoveAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Database cascades remove its movies, series, seasons and episodes
        await db.LibraryFolders.Where(f => f.Id == id).ExecuteDeleteAsync(ct);
    }

    /// <summary>Absolute path without a trailing separator ("D:\" stays "D:\").</summary>
    internal static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="folder"/>.</summary>
    internal static bool IsInside(string path, string folder)
    {
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
