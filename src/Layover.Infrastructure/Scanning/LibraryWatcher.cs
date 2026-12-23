using Layover.Core.Parsing;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Scanning;

/// <summary>
/// Watches every connected library folder and scans once things have been quiet for a few seconds, so movies
/// copied in (or deleted, or renamed) show up without pressing Scan. A file still being copied keeps raising
/// events, which keeps pushing the scan back until the copy finishes.
/// </summary>
public sealed class LibraryWatcher : IDisposable
{
    public static readonly TimeSpan DefaultQuietPeriod = TimeSpan.FromSeconds(8);

    private readonly ILibraryFolderService _folders;
    private readonly ILibraryScanner _scanner;
    private readonly ISettingsService _settings;
    private readonly ILogger<LibraryWatcher> _log;
    private readonly TimeSpan _quiet;
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private readonly Timer _timer;
    private readonly Lock _gate = new();
    private bool _disposed;

    public LibraryWatcher(ILibraryFolderService folders, ILibraryScanner scanner, ISettingsService settings,
                          ILogger<LibraryWatcher> log, TimeSpan? quietPeriod = null)
    {
        _folders = folders;
        _scanner = scanner;
        _settings = settings;
        _log = log;
        _quiet = quietPeriod ?? DefaultQuietPeriod;
        _timer = new Timer(_ => _ = ScanNowAsync());
    }

    /// <summary>The folders being watched right now.</summary>
    public IReadOnlyCollection<string> WatchedFolders
    {
        get { lock (_gate) return _watchers.Keys.ToList(); }
    }

    /// <summary>
    /// Matches the watchers to the connected libraries (and to the setting). Cheap when nothing changed, so it
    /// is called after every library change and drive check.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await _refreshing.WaitAsync(ct);
        try
        {
            var wanted = _settings.Current.WatchLibraryFolders
                ? (await _folders.GetAllAsync(ct)).Where(f => f.IsAvailable).Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : [];

            lock (_gate)
            {
                if (_disposed) return;
                foreach (var gone in _watchers.Keys.Where(p => !wanted.Contains(p)).ToList())
                {
                    _watchers[gone].Dispose();
                    _watchers.Remove(gone);
                    _log.LogInformation("Stopped watching {Path}", gone);
                }
                foreach (var path in wanted.Where(p => !_watchers.ContainsKey(p)))
                {
                    if (Create(path) is { } watcher)
                    {
                        _watchers[path] = watcher;
                        _log.LogInformation("Watching {Path} for changes", path);
                    }
                }
            }
        }
        finally
        {
            _refreshing.Release();
        }
    }

    private FileSystemWatcher? Create(string root)
    {
        try
        {
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => OnChanged(root, e.FullPath);
            watcher.Changed += (_, e) => OnChanged(root, e.FullPath);
            watcher.Deleted += (_, e) => OnChanged(root, e.FullPath);
            watcher.Renamed += (_, e) => { OnChanged(root, e.OldFullPath); OnChanged(root, e.FullPath); };
            watcher.Error += (_, e) => OnError(root, e.GetException());
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Couldn't watch {Path}; it will still be scanned at startup and on request", root);
            return null;
        }
    }

    private void OnChanged(string root, string path)
    {
        if (!IsRelevant(root, path)) return;
        _log.LogDebug("Library change: {Path}", path);
        ScheduleScan();
    }

    // Too many changes at once overflows the buffer, and a drive pulled out ends the watcher. Either way, scan
    // (it marks what's gone), and drop the watcher so the next refresh makes a fresh one if the folder is back.
    private void OnError(string root, Exception ex)
    {
        _log.LogInformation(ex, "Watching {Path} hit an error; scanning to catch up", root);
        lock (_gate)
        {
            if (_watchers.Remove(root, out var watcher)) watcher.Dispose();
        }
        ScheduleScan();
    }

    /// <summary>Starts (or restarts) the quiet period.</summary>
    private void ScheduleScan()
    {
        lock (_gate)
        {
            if (!_disposed) _timer.Change(_quiet, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task ScanNowAsync()
    {
        // A scan already running (startup, a drive coming back, the user) may have started before this change: try again later
        if (_scanner.IsScanning)
        {
            ScheduleScan();
            return;
        }
        try
        {
            if (await _scanner.ScanAsync() is null && _scanner.IsScanning) ScheduleScan();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Scan after a library change failed");
        }
    }

    /// <summary>
    /// Videos and subtitles count, and so does anything without an extension (most likely a folder: deleting or
    /// renaming one raises a single event for it). Hidden places like $RECYCLE.BIN and dot folders don't.
    /// </summary>
    public static bool IsRelevant(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return false;

        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts.Any(p => p.StartsWith('.') || p.StartsWith('$') || p.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)))
            return false;

        var extension = Path.GetExtension(path);
        return extension.Length == 0
               || FileFilters.VideoExtensions.Contains(extension)
               || SubtitleFinder.Extensions.Contains(extension)
               || IsFolderLike(extension);
    }

    // "Movie (2010)" has no extension, but "Mr. Robot (2015)" has ".Robot (2015)": names with spaces or brackets
    // after the last dot are folders, not file types
    private static bool IsFolderLike(string extension) =>
        extension.Length > 6 || extension.Any(c => c is ' ' or '(' or ')' or '[' or ']');

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var w in _watchers.Values) w.Dispose();
            _watchers.Clear();
        }
        _timer.Dispose();
    }
}
