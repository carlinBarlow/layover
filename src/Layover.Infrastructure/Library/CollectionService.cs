using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Library;

/// <summary><see cref="ICollectionService"/> over EF Core. Every change is one short transaction.</summary>
public sealed class CollectionService(IDbContextFactory<LayoverDbContext> dbFactory, TimeProvider? clock = null) : ICollectionService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // Queue edits read the current order and write it back; one at a time so two quick clicks can't interleave
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ collections

    public async Task<int> CreateAsync(string name)
    {
        name = CheckName(name);
        await using var db = await dbFactory.CreateDbContextAsync();
        await EnsureNameFreeAsync(db, name, null);
        var collection = new Collection { Name = name, CreatedUtc = Now };
        db.Collections.Add(collection);
        await db.SaveChangesAsync();
        return collection.Id;
    }

    public async Task RenameAsync(int collectionId, string name)
    {
        name = CheckName(name);
        await using var db = await dbFactory.CreateDbContextAsync();
        await EnsureNameFreeAsync(db, name, collectionId);
        await db.Collections.Where(c => c.Id == collectionId && !c.IsFlightQueue)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Name, name));
    }

    public async Task DeleteAsync(int collectionId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        // Items go with it (cascade); SQLite only cascades with foreign keys on, which EF Core turns on
        await db.Collections.Where(c => c.Id == collectionId && !c.IsFlightQueue).ExecuteDeleteAsync();
    }

    public async Task<IReadOnlyList<CollectionChoice>> GetChoicesAsync(LibraryItemKind kind, int mediaId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Collections.AsNoTracking()
            .Where(c => !c.IsFlightQueue)
            .OrderBy(c => c.Name)
            .Select(c => new CollectionChoice(c.Id, c.Name, c.Items.Any(i => i.Kind == kind && i.MediaId == mediaId)))
            .ToListAsync();
    }

    public async Task SetMembershipAsync(LibraryItemKind kind, int mediaId, IReadOnlyCollection<int> collectionIds)
    {
        CheckCollectable(kind);
        await _writeLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var wanted = await db.Collections.Where(c => collectionIds.Contains(c.Id) && !c.IsFlightQueue).Select(c => c.Id).ToListAsync();
            var current = await db.CollectionItems
                .Where(i => i.Kind == kind && i.MediaId == mediaId && db.Collections.Any(c => c.Id == i.CollectionId && !c.IsFlightQueue))
                .ToListAsync();

            db.CollectionItems.RemoveRange(current.Where(i => !wanted.Contains(i.CollectionId)));
            foreach (var id in wanted.Where(id => current.All(i => i.CollectionId != id)))
                db.CollectionItems.Add(new CollectionItem { CollectionId = id, Kind = kind, MediaId = mediaId, AddedUtc = Now });
            await db.SaveChangesAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task RemoveAsync(int collectionId, LibraryItemKind kind, int mediaId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.CollectionItems.Where(i => i.CollectionId == collectionId && i.Kind == kind && i.MediaId == mediaId).ExecuteDeleteAsync();
    }

    // ------------------------------------------------------------------ flight queue

    public async Task<int> AddToFlightQueueAsync(LibraryItemKind kind, IReadOnlyList<int> mediaIds)
    {
        if (kind is not (LibraryItemKind.Movie or LibraryItemKind.Episode))
            throw new ArgumentException("The Flight Queue holds movies and episodes.", nameof(kind));
        if (mediaIds.Count == 0) return 0;

        await _writeLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var queue = await QueueAsync(db);
            var queued = await db.CollectionItems.Where(i => i.CollectionId == queue.Id).ToListAsync();
            var next = queued.Count == 0 ? 0 : queued.Max(i => i.Position) + 1;

            var added = 0;
            foreach (var id in mediaIds.Distinct())
            {
                if (queued.Any(i => i.Kind == kind && i.MediaId == id)) continue;
                db.CollectionItems.Add(new CollectionItem { CollectionId = queue.Id, Kind = kind, MediaId = id, Position = next++, AddedUtc = Now });
                added++;
            }
            await db.SaveChangesAsync();
            return added;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task RemoveFromFlightQueueAsync(LibraryItemKind kind, int mediaId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.CollectionItems
            .Where(i => i.Kind == kind && i.MediaId == mediaId && db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue))
            .ExecuteDeleteAsync();
    }

    public async Task MoveInFlightQueueAsync(LibraryItemKind kind, int mediaId, int places)
    {
        if (places == 0) return;
        await _writeLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var queue = await db.Collections.FirstOrDefaultAsync(c => c.IsFlightQueue);
            if (queue is null) return;

            var items = await db.CollectionItems.Where(i => i.CollectionId == queue.Id)
                .OrderBy(i => i.Position).ThenBy(i => i.Id).ToListAsync();
            var from = items.FindIndex(i => i.Kind == kind && i.MediaId == mediaId);
            if (from < 0) return;

            var item = items[from];
            items.RemoveAt(from);
            items.Insert(Math.Clamp(from + places, 0, items.Count), item);
            for (var i = 0; i < items.Count; i++) items[i].Position = i;   // renumber: keeps positions small and unique
            await db.SaveChangesAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task ClearFlightQueueAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.CollectionItems.Where(i => db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue)).ExecuteDeleteAsync();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The Flight Queue's row, created the first time something is queued.</summary>
    private async Task<Collection> QueueAsync(LayoverDbContext db)
    {
        var queue = await db.Collections.FirstOrDefaultAsync(c => c.IsFlightQueue);
        if (queue is not null) return queue;
        queue = new Collection { Name = "Flight Queue", IsFlightQueue = true, CreatedUtc = Now };
        db.Collections.Add(queue);
        await db.SaveChangesAsync();
        return queue;
    }

    private static string CheckName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Give the collection a name.");
        if (name.Length > 100) throw new InvalidOperationException("That name is too long.");
        return name;
    }

    private static async Task EnsureNameFreeAsync(LayoverDbContext db, string name, int? exceptId)
    {
        // Name uses NOCASE collation, so this comparison ignores case
        if (await db.Collections.AnyAsync(c => !c.IsFlightQueue && c.Name == name && c.Id != exceptId))
            throw new InvalidOperationException($"There's already a collection called \"{name}\".");
    }

    private static void CheckCollectable(LibraryItemKind kind)
    {
        if (kind is not (LibraryItemKind.Movie or LibraryItemKind.Series))
            throw new ArgumentException("Collections hold movies and shows.", nameof(kind));
    }
}
