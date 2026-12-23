using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Core.Settings;
using Layover.Infrastructure.Scanning;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class LibraryWatcherTests : IDisposable
{
    private const string Root = @"D:\Movies";
    private readonly TempFolder _disk = new();

    public void Dispose() => _disk.Dispose();

    [Theory]
    [InlineData(@"D:\Movies\Alien (1979)\Alien (1979).mkv")]
    [InlineData(@"D:\Movies\Alien (1979)\Alien (1979).en.srt")]
    [InlineData(@"D:\Movies\Alien (1979)")]              // a folder deleted or renamed
    [InlineData(@"D:\Movies\Mr. Robot (2015)")]          // a dot in a folder name isn't an extension
    [InlineData(@"D:\Movies\Show\Season 01")]
    [InlineData(@"D:\Movies\Loose.Movie.2017.1080p.MP4")]
    public void Videos_subtitles_and_folders_count(string path) => Assert.True(LibraryWatcher.IsRelevant(Root, path));

    [Theory]
    [InlineData(@"D:\Movies\Alien (1979)\poster.jpg")]
    [InlineData(@"D:\Movies\Alien (1979)\Alien (1979).mkv.part")]  // still downloading; the rename to .mkv counts
    [InlineData(@"D:\Movies\desktop.ini")]
    [InlineData(@"D:\Movies\$RECYCLE.BIN\S-1-5\film.mkv")]
    [InlineData(@"D:\Movies\.thumbnails\film.mkv")]
    [InlineData(@"D:\Movies\System Volume Information\x")]
    [InlineData(@"D:\Other\film.mkv")]
    public void Other_files_and_hidden_places_do_not(string path) => Assert.False(LibraryWatcher.IsRelevant(Root, path));

    [Fact]
    public async Task A_burst_of_changes_scans_once_after_things_go_quiet()
    {
        _disk.Create(@"Movies\placeholder.txt");
        var root = _disk.PathOf("Movies");
        var scanner = new CountingScanner();
        using var watcher = new LibraryWatcher(new OneFolder(root), scanner, new Settings(), NullLogger<LibraryWatcher>.Instance,
                                               TimeSpan.FromMilliseconds(400));
        await watcher.RefreshAsync();
        Assert.Equal([root], watcher.WatchedFolders);

        Directory.CreateDirectory(Path.Combine(root, "Alien (1979)"));
        for (var i = 0; i < 5; i++)
        {
            await File.AppendAllTextAsync(Path.Combine(root, "Alien (1979)", "Alien (1979).mkv"), new string('x', 1000));
            await Task.Delay(100);   // shorter than the quiet period: keeps pushing the scan back
        }
        Assert.Equal(0, scanner.Scans);

        await WaitUntil(() => scanner.Scans > 0);
        await Task.Delay(800);
        Assert.Equal(1, scanner.Scans);
    }

    [Fact]
    public async Task Ignored_files_do_not_scan_and_turning_it_off_stops_watching()
    {
        _disk.Create(@"Movies\placeholder.txt");
        var root = _disk.PathOf("Movies");
        var scanner = new CountingScanner();
        var settings = new Settings();
        using var watcher = new LibraryWatcher(new OneFolder(root), scanner, settings, NullLogger<LibraryWatcher>.Instance,
                                               TimeSpan.FromMilliseconds(200));
        await watcher.RefreshAsync();

        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello");
        await Task.Delay(700);
        Assert.Equal(0, scanner.Scans);

        settings.Current.WatchLibraryFolders = false;
        await watcher.RefreshAsync();
        Assert.Empty(watcher.WatchedFolders);
        await File.WriteAllTextAsync(Path.Combine(root, "film.mkv"), "x");
        await Task.Delay(700);
        Assert.Equal(0, scanner.Scans);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++) await Task.Delay(100);
        Assert.True(condition());
    }

    private sealed class CountingScanner : ILibraryScanner
    {
        private int _scans;
        public int Scans => Volatile.Read(ref _scans);
        public bool IsScanning => false;
        public event EventHandler<ScanProgress>? ProgressChanged { add { } remove { } }
        public event EventHandler<ScanSummary?>? ScanCompleted { add { } remove { } }

        public Task<ScanSummary?> ScanAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _scans);
            return Task.FromResult<ScanSummary?>(new ScanSummary(0, 0, 0, 0, 0, 0, 0, TimeSpan.Zero));
        }
    }

    private sealed class OneFolder(string path) : ILibraryFolderService
    {
        public Task<IReadOnlyList<LibraryFolderInfo>> GetAllAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LibraryFolderInfo>>([new LibraryFolderInfo(1, path, LibraryKind.Movies, true, null, 0, 0)]);
        public Task<LibraryFolder> AddAsync(string path, LibraryKind kind, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AvailabilityChange> RefreshAvailabilityAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Settings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public string? TmdbApiKey => null;
        public Task SaveAsync() => Task.CompletedTask;
    }
}
