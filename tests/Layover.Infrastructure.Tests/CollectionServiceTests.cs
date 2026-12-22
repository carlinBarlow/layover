using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Playback;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Tests;

public sealed class CollectionServiceTests : IAsyncLifetime
{
    private TestDatabase _db = null!;
    private CollectionService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _service = new CollectionService(_db);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------- collections

    [Fact]
    public async Task Collections_are_created_renamed_and_listed_by_name()
    {
        var b = await _service.CreateAsync("  Nolan  ");
        var a = await _service.CreateAsync("Animation");
        await _service.RenameAsync(b, "Christopher Nolan");

        var choices = await _service.GetChoicesAsync(LibraryItemKind.Movie, 1);

        Assert.Equal([(a, "Animation"), (b, "Christopher Nolan")], choices.Select(c => (c.Id, c.Name)));
    }

    [Fact]
    public async Task Names_must_be_given_and_unique_ignoring_case()
    {
        var id = await _service.CreateAsync("Kids");
        await _service.CreateAsync("Comfort");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync("   "));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.CreateAsync("KIDS"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.RenameAsync(id, "comfort"));
        await _service.RenameAsync(id, "KIDS");   // a new case for its own name is fine
    }

    [Fact]
    public async Task Membership_is_set_from_the_ticked_collections()
    {
        var a = await _service.CreateAsync("A");
        var b = await _service.CreateAsync("B");
        var c = await _service.CreateAsync("C");

        await _service.SetMembershipAsync(LibraryItemKind.Series, 4, [a, b]);
        await _service.SetMembershipAsync(LibraryItemKind.Series, 4, [b, c]);

        var choices = await _service.GetChoicesAsync(LibraryItemKind.Series, 4);
        Assert.Equal([false, true, true], choices.Select(x => x.Contains));
        Assert.All(await _service.GetChoicesAsync(LibraryItemKind.Movie, 4), x => Assert.False(x.Contains));   // same id, other kind
    }

    [Fact]
    public async Task Collections_hold_movies_and_shows_only()
    {
        var a = await _service.CreateAsync("A");

        await Assert.ThrowsAsync<ArgumentException>(() => _service.SetMembershipAsync(LibraryItemKind.Episode, 1, [a]));
    }

    [Fact]
    public async Task Removing_and_deleting()
    {
        var a = await _service.CreateAsync("A");
        await _service.SetMembershipAsync(LibraryItemKind.Movie, 1, [a]);
        await _service.SetMembershipAsync(LibraryItemKind.Movie, 2, [a]);

        await _service.RemoveAsync(a, LibraryItemKind.Movie, 1);
        Assert.Equal([2], await ItemIds(a));

        await _service.DeleteAsync(a);
        await using var db = _db.CreateDbContext();
        Assert.Equal(0, await db.Collections.CountAsync());
        Assert.Equal(0, await db.CollectionItems.CountAsync());   // cascaded
    }

    // ---------------------------------------------------------------- flight queue

    [Fact]
    public async Task The_queue_keeps_order_and_skips_what_is_already_in_it()
    {
        Assert.Equal(2, await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [5, 6]));
        Assert.Equal(2, await _service.AddToFlightQueueAsync(LibraryItemKind.Episode, [5, 7]));   // same id as a movie is fine
        Assert.Equal(0, await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [6, 6]));

        Assert.Equal(["Movie 5", "Movie 6", "Episode 5", "Episode 7"], await Queue());
    }

    [Fact]
    public async Task The_queue_is_not_offered_as_a_collection()
    {
        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [1]);
        await _service.CreateAsync("Flight Queue");   // a user collection may share the name

        var choice = Assert.Single(await _service.GetChoicesAsync(LibraryItemKind.Movie, 1));
        Assert.False(choice.Contains);
    }

    [Fact]
    public async Task The_queue_holds_movies_and_episodes_only() =>
        await Assert.ThrowsAsync<ArgumentException>(() => _service.AddToFlightQueueAsync(LibraryItemKind.Series, [1]));

    [Fact]
    public async Task Items_move_within_the_queue_and_stop_at_the_ends()
    {
        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [1, 2, 3]);

        await _service.MoveInFlightQueueAsync(LibraryItemKind.Movie, 3, -1);
        Assert.Equal(["Movie 1", "Movie 3", "Movie 2"], await Queue());

        await _service.MoveInFlightQueueAsync(LibraryItemKind.Movie, 1, -1);   // already first
        await _service.MoveInFlightQueueAsync(LibraryItemKind.Movie, 1, 10);
        Assert.Equal(["Movie 3", "Movie 2", "Movie 1"], await Queue());

        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [4]);
        Assert.Equal(["Movie 3", "Movie 2", "Movie 1", "Movie 4"], await Queue());
    }

    [Fact]
    public async Task Removing_and_clearing_the_queue_leaves_collections_alone()
    {
        var a = await _service.CreateAsync("A");
        await _service.SetMembershipAsync(LibraryItemKind.Movie, 1, [a]);
        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [1, 2]);

        await _service.RemoveFromFlightQueueAsync(LibraryItemKind.Movie, 1);
        Assert.Equal(["Movie 2"], await Queue());

        await _service.ClearFlightQueueAsync();
        Assert.Empty(await Queue());
        Assert.Equal([1], await ItemIds(a));
    }

    [Fact]
    public async Task Finishing_something_takes_it_off_the_queue()
    {
        var playback = new PlaybackStateService(_db);
        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [1, 2]);
        await _service.AddToFlightQueueAsync(LibraryItemKind.Episode, [1, 2, 3]);

        await playback.SaveProgressAsync(MediaKind.Movie, 1, 60_000, 3_600_000);    // started, stays
        await playback.SaveProgressAsync(MediaKind.Movie, 2, 3_500_000, 3_600_000); // finished
        await playback.SetWatchedAsync(MediaKind.Episode, [1, 2], true);

        Assert.Equal(["Movie 1", "Episode 3"], await Queue());
    }

    [Fact]
    public async Task Something_already_watched_can_be_queued_to_watch_again()
    {
        var playback = new PlaybackStateService(_db);
        await playback.SetWatchedAsync(MediaKind.Movie, 1, true);
        await _service.AddToFlightQueueAsync(LibraryItemKind.Movie, [1]);

        await playback.SetWatchedAsync(MediaKind.Movie, [1], true);   // no change: it was already watched
        Assert.Equal(["Movie 1"], await Queue());

        await playback.SaveProgressAsync(MediaKind.Movie, 1, 60_000, 3_600_000);     // the rewatch starts
        await playback.SaveProgressAsync(MediaKind.Movie, 1, 3_500_000, 3_600_000);  // and finishes
        Assert.Empty(await Queue());
    }

    // ---------------------------------------------------------------- helpers

    private async Task<List<string>> Queue()
    {
        await using var db = _db.CreateDbContext();
        var items = await db.CollectionItems
            .Where(i => db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue))
            .OrderBy(i => i.Position)
            .Select(i => new { i.Kind, i.MediaId })
            .ToListAsync();
        return items.Select(i => $"{i.Kind} {i.MediaId}").ToList();
    }

    private async Task<List<int>> ItemIds(int collectionId)
    {
        await using var db = _db.CreateDbContext();
        return await db.CollectionItems.Where(i => i.CollectionId == collectionId).OrderBy(i => i.MediaId).Select(i => i.MediaId).ToListAsync();
    }
}
