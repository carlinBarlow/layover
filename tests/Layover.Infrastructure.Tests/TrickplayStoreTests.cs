using Layover.Core;
using Layover.Core.Models;
using Layover.Infrastructure.Playback;

namespace Layover.Infrastructure.Tests;

public sealed class TrickplayStoreTests : IDisposable
{
    private readonly TempFolder _disk = new();
    private readonly TrickplayStore _store;

    public TrickplayStoreTests() => _store = new TrickplayStore(_disk.PathOf("trickplay"));

    public void Dispose() => _disk.Dispose();

    private static TrickplayManifest Manifest(long size = 100) =>
        new(TrickplayManifest.CurrentVersion, size, DateTime.UnixEpoch, 10_000, 2000, 320, 136, 10, 10, 5);

    private void Write(MediaKind kind, int id, long size = 100)
    {
        var temp = _store.BeginWrite(kind, id);
        File.WriteAllBytes(Path.Combine(temp, TrickplayManifest.SheetName(0)), [1, 2, 3]);
        _store.Commit(kind, id, temp, Manifest(size));
    }

    [Fact]
    public void A_committed_set_loads_back()
    {
        Write(MediaKind.Movie, 7);

        Assert.Equal(Manifest(), _store.Load(MediaKind.Movie, 7));
        Assert.True(File.Exists(_store.SheetPath(MediaKind.Movie, 7, 0)));
        Assert.Null(_store.Load(MediaKind.Episode, 7));   // other kind, same id
        Assert.False(Directory.Exists(_store.FolderFor(MediaKind.Movie, 7) + ".tmp"));
    }

    [Fact]
    public void A_new_set_replaces_the_old_and_an_abandoned_one_leaves_nothing()
    {
        Write(MediaKind.Movie, 7, size: 100);
        Write(MediaKind.Movie, 7, size: 200);
        Assert.Equal(200, _store.Load(MediaKind.Movie, 7)!.FileSize);

        var temp = _store.BeginWrite(MediaKind.Episode, 3);
        _store.Abandon(temp);
        Assert.Null(_store.Load(MediaKind.Episode, 3));
        Assert.False(Directory.Exists(temp));
    }

    [Fact]
    public void A_damaged_manifest_reads_as_none()
    {
        Write(MediaKind.Movie, 7);
        File.WriteAllText(Path.Combine(_store.FolderFor(MediaKind.Movie, 7), "manifest.json"), "{ not json");
        Assert.Null(_store.Load(MediaKind.Movie, 7));
    }

    [Fact]
    public void Leftovers_and_titles_gone_from_the_library_are_removed()
    {
        Write(MediaKind.Movie, 1);
        Write(MediaKind.Movie, 2);
        _store.BeginWrite(MediaKind.Episode, 5);   // an interrupted run

        var removed = _store.RemoveExcept(new HashSet<string> { TrickplayStore.Key(MediaKind.Movie, 1) });

        Assert.Equal(2, removed);
        Assert.NotNull(_store.Load(MediaKind.Movie, 1));
        Assert.Null(_store.Load(MediaKind.Movie, 2));
    }

    [Fact]
    public void Size_and_delete_all()
    {
        Assert.Equal(0, _store.SizeInBytes());
        Write(MediaKind.Movie, 1);
        Assert.True(_store.SizeInBytes() > 3);

        Assert.True(_store.DeleteAll() > 0);
        Assert.Equal(0, _store.SizeInBytes());
    }
}
