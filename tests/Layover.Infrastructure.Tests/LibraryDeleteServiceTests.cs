using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Playback;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class LibraryDeleteServiceTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private readonly TempFolder _previews = new();
    private readonly FakeRecycleBin _bin = new();
    private readonly RecommendationServiceTests.FakeDownloads _downloads = new();
    private TestDatabase _db = null!;
    private TrickplayStore _trickplay = null!;
    private LibraryDeleteService _deletes = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _trickplay = new TrickplayStore(_previews.Root);
        _deletes = new LibraryDeleteService(_db, _bin, _trickplay, _downloads, NullLogger<LibraryDeleteService>.Instance);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        _previews.Dispose();
        return Task.CompletedTask;
    }

    private async Task ScanAsync()
    {
        var folders = new LibraryFolderService(_db);
        if (Directory.Exists(_disk.PathOf("Movies"))) await folders.AddAsync(_disk.PathOf("Movies"), LibraryKind.Movies);
        if (Directory.Exists(_disk.PathOf("TV"))) await folders.AddAsync(_disk.PathOf("TV"), LibraryKind.TvShows);
        await new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance).ScanAsync();
    }

    private async Task<int> MovieIdAsync(string fileName)
    {
        await using var db = _db.CreateDbContext();
        return (await db.Movies.ToListAsync()).Single(m => Path.GetFileName(m.FilePath) == fileName).Id;
    }

    [Fact]
    public async Task A_movie_in_its_own_folder_is_recycled_with_its_history_and_collections()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv", @"Movies\Heat (1995)\Heat (1995).en.srt",
                     @"Movies\Heat (1995)\Featurettes\Making of.mkv", @"Movies\Tenet (2020)\Tenet (2020).mkv");
        await ScanAsync();
        var heat = await MovieIdAsync("Heat (1995).mkv");
        var tenet = await MovieIdAsync("Tenet (2020).mkv");
        await using (var db = _db.CreateDbContext())
        {
            await db.Movies.Where(m => m.Id == heat).ExecuteUpdateAsync(u => u.SetProperty(m => m.TmdbId, 949));
            var queue = new Collection { Name = "Flight Queue", IsFlightQueue = true };
            queue.Items.Add(new CollectionItem { Kind = LibraryItemKind.Movie, MediaId = heat });
            queue.Items.Add(new CollectionItem { Kind = LibraryItemKind.Movie, MediaId = tenet, Position = 1 });
            db.Collections.Add(queue);
            db.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Movie, MediaId = heat, IsWatched = true });
            db.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Movie, MediaId = tenet, PositionMs = 5000 });
            await db.SaveChangesAsync();
        }
        _previews.Create($@"{TrickplayStore.Key(MediaKind.Movie, heat)}\manifest.json");
        _downloads.Forget = (_, _, _) => true;

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, heat);
        Assert.Null(preview.Problem);
        Assert.Equal("Heat (1995)", preview.Title);
        Assert.True(preview.Plan!.IsFolder);
        Assert.Equal(3, preview.FileCount);

        var result = await _deletes.DeleteAsync(preview);

        Assert.True(result.Deleted);
        Assert.Equal("Deleted Heat (1995) and removed it from Radarr. The files are in the Recycle Bin.", result.Message);
        Assert.Equal([_disk.PathOf(@"Movies\Heat (1995)")], _bin.Recycled);
        Assert.False(Directory.Exists(_disk.PathOf(@"Movies\Heat (1995)")));
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Tenet (2020)\Tenet (2020).mkv")));
        Assert.False(Directory.Exists(_trickplay.FolderFor(MediaKind.Movie, heat)));
        Assert.Equal([(ArrApp.Radarr, (int?)949, _disk.PathOf(@"Movies\Heat (1995)"))], _downloads.Forgotten);

        await using var check = _db.CreateDbContext();
        Assert.Equal([tenet], await check.Movies.Select(m => m.Id).ToListAsync());
        Assert.Equal([tenet], await check.PlaybackStates.Select(p => p.MediaId).ToListAsync());
        Assert.Equal([tenet], await check.CollectionItems.Select(c => c.MediaId).ToListAsync());
    }

    [Fact]
    public async Task A_loose_movie_leaves_the_rest_of_the_library_alone()
    {
        _disk.Create(@"Movies\Heat.1995.mkv", @"Movies\Heat.1995.en.srt", @"Movies\Tenet.2020.mkv", @"Movies\Tenet.2020.en.srt");
        await ScanAsync();

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, await MovieIdAsync("Heat.1995.mkv"));
        var result = await _deletes.DeleteAsync(preview);

        Assert.True(result.Deleted);
        Assert.False(preview.Plan!.IsFolder);
        Assert.Equal([_disk.PathOf(@"Movies\Heat.1995.mkv"), _disk.PathOf(@"Movies\Heat.1995.en.srt")], _bin.Recycled);
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Tenet.2020.mkv")));
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Tenet.2020.en.srt")));
        Assert.Equal("Deleted Heat (1995). The files are in the Recycle Bin.", result.Message);
    }

    [Fact]
    public async Task A_folder_with_another_movie_further_down_is_not_recycled_whole()
    {
        _disk.Create(@"Movies\Alien (1979)\Alien (1979).mkv", @"Movies\Alien (1979)\Aliens (1986)\Aliens (1986).mkv");
        await ScanAsync();

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, await MovieIdAsync("Alien (1979).mkv"));

        Assert.False(preview.Plan!.IsFolder);
        Assert.Equal([_disk.PathOf(@"Movies\Alien (1979)\Alien (1979).mkv")], preview.Plan.Paths);
    }

    [Fact]
    public async Task A_show_goes_with_its_folder_and_every_episode_record()
    {
        _disk.Create(@"TV\Frieren (2023)\Season 01\Frieren S01E01.mkv", @"TV\Frieren (2023)\Season 01\Frieren S01E02.mkv",
                     @"TV\Other Show\Season 01\Other Show S01E01.mkv");
        await ScanAsync();
        int frieren, keepEpisode;
        List<int> episodes;
        await using (var db = _db.CreateDbContext())
        {
            frieren = (await db.Series.ToListAsync()).Single(s => s.FolderPath.EndsWith("Frieren (2023)")).Id;
            episodes = await db.Episodes.Where(e => e.SeriesId == frieren).Select(e => e.Id).ToListAsync();
            keepEpisode = await db.Episodes.Where(e => e.SeriesId != frieren).Select(e => e.Id).SingleAsync();
            var queue = new Collection { Name = "Flight Queue", IsFlightQueue = true };
            queue.Items.Add(new CollectionItem { Kind = LibraryItemKind.Episode, MediaId = episodes[0] });
            queue.Items.Add(new CollectionItem { Kind = LibraryItemKind.Episode, MediaId = keepEpisode, Position = 1 });
            var anime = new Collection { Name = "Anime" };
            anime.Items.Add(new CollectionItem { Kind = LibraryItemKind.Series, MediaId = frieren });
            db.Collections.AddRange(queue, anime);
            db.PlaybackStates.AddRange(episodes.Select(e => new PlaybackState { Kind = MediaKind.Episode, MediaId = e, IsWatched = true }));
            db.PlaybackStates.Add(new PlaybackState { Kind = MediaKind.Episode, MediaId = keepEpisode, IsWatched = true });
            await db.SaveChangesAsync();
        }
        _previews.Create($@"{TrickplayStore.Key(MediaKind.Episode, episodes[1])}\manifest.json");
        _downloads.Forget = (_, _, _) => true;

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Series, frieren);
        var result = await _deletes.DeleteAsync(preview);

        Assert.True(result.Deleted);
        Assert.Equal(2, preview.FileCount);
        Assert.Equal([_disk.PathOf(@"TV\Frieren (2023)")], _bin.Recycled);
        Assert.True(Directory.Exists(_disk.PathOf(@"TV\Other Show")));
        Assert.False(Directory.Exists(_trickplay.FolderFor(MediaKind.Episode, episodes[1])));
        Assert.Equal(ArrApp.Sonarr, _downloads.Forgotten.Single().App);

        await using var check = _db.CreateDbContext();
        Assert.Single(await check.Series.ToListAsync());
        Assert.Equal(0, await check.Seasons.CountAsync(s => s.SeriesId == frieren));
        Assert.Equal([keepEpisode], await check.Episodes.Select(e => e.Id).ToListAsync());
        Assert.Equal([keepEpisode], await check.PlaybackStates.Select(p => p.MediaId).ToListAsync());
        Assert.Equal([keepEpisode], await check.CollectionItems.Select(c => c.MediaId).ToListAsync());
    }

    [Fact]
    public async Task Declining_the_recycle_step_changes_nothing()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv");
        await ScanAsync();
        var id = await MovieIdAsync("Heat (1995).mkv");
        _bin.Answer = false;

        var result = await _deletes.DeleteAsync(await _deletes.PreviewAsync(LibraryItemKind.Movie, id));

        Assert.False(result.Deleted);
        Assert.Equal("Nothing was deleted.", result.Message);
        Assert.Empty(_downloads.Forgotten);
        await using var check = _db.CreateDbContext();
        Assert.Equal(1, await check.Movies.CountAsync());
    }

    [Fact]
    public async Task A_file_in_use_keeps_everything()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv");
        await ScanAsync();
        var id = await MovieIdAsync("Heat (1995).mkv");
        _bin.Error = new IOException("The file is open in another program.");

        var result = await _deletes.DeleteAsync(await _deletes.PreviewAsync(LibraryItemKind.Movie, id));

        Assert.False(result.Deleted);
        Assert.Equal("Nothing was deleted. The file is open in another program.", result.Message);
        await using var check = _db.CreateDbContext();
        Assert.Equal(1, await check.Movies.CountAsync());
    }

    [Fact]
    public async Task Sonarr_being_down_still_deletes_and_says_so()
    {
        _disk.Create(@"TV\Frieren (2023)\Season 01\Frieren S01E01.mkv");
        await ScanAsync();
        int id;
        await using (var db = _db.CreateDbContext()) id = await db.Series.Select(s => s.Id).SingleAsync();
        _downloads.Forget = null;

        var result = await _deletes.DeleteAsync(await _deletes.PreviewAsync(LibraryItemKind.Series, id));

        Assert.True(result.Deleted);
        Assert.Contains("Couldn't remove it from Sonarr (Sonarr isn't running.), so remove it there, or it may download again", result.Message);
        await using var check = _db.CreateDbContext();
        Assert.Equal(0, await check.Series.CountAsync());
    }

    [Fact]
    public async Task Files_already_gone_only_remove_the_record()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv");
        await ScanAsync();
        var id = await MovieIdAsync("Heat (1995).mkv");
        _disk.Delete(@"Movies\Heat (1995)\Heat (1995).mkv");

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, id);
        var result = await _deletes.DeleteAsync(preview);

        Assert.Empty(preview.Plan!.Paths);
        Assert.True(result.Deleted);
        Assert.Empty(_bin.Recycled);
        Assert.Equal("Deleted Heat (1995).", result.Message);
    }

    [Fact]
    public async Task A_disconnected_drive_is_refused()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv");
        await ScanAsync();
        var id = await MovieIdAsync("Heat (1995).mkv");
        await using (var db = _db.CreateDbContext())
            await db.LibraryFolders.ExecuteUpdateAsync(u => u.SetProperty(f => f.IsAvailable, false));

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, id);

        Assert.Null(preview.Plan);
        Assert.Contains("isn't connected", preview.Problem);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _deletes.DeleteAsync(preview));
    }

    [Fact]
    public async Task A_drive_without_a_recycle_bin_is_flagged()
    {
        _disk.Create(@"Movies\Heat (1995)\Heat (1995).mkv");
        await ScanAsync();
        _bin.HasBin = false;

        var preview = await _deletes.PreviewAsync(LibraryItemKind.Movie, await MovieIdAsync("Heat (1995).mkv"));
        var result = await _deletes.DeleteAsync(preview);

        Assert.True(preview.Permanent);
        Assert.Equal("Deleted Heat (1995).", result.Message);
    }

    /// <summary>Deletes for real (the files are in a temp folder) and records what it was given.</summary>
    private sealed class FakeRecycleBin : IRecycleBin
    {
        public List<string> Recycled { get; } = [];
        public bool Answer { get; set; } = true;
        public bool HasBin { get; set; } = true;
        public IOException? Error { get; set; }

        public bool HasRecycleBin(string path) => HasBin;

        public bool Recycle(IReadOnlyList<string> paths)
        {
            if (Error is not null) throw Error;
            if (!Answer) return false;
            foreach (var p in paths)
            {
                if (Directory.Exists(p)) Directory.Delete(p, recursive: true);
                else File.Delete(p);
                Recycled.Add(p);
            }
            return true;
        }
    }
}
