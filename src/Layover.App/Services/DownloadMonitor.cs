using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.Core.Downloads;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>
/// Notices when Radarr or Sonarr moves a finished download into the library, and says so: "Inception was added to
/// your library". The folder watcher normally scans the new file in by itself; when watching is turned off this
/// starts the scan. Polls Radarr and Sonarr's history every 30 seconds while either is set up.
/// </summary>
/// <remarks>
/// Each new file is also probed and compared with the download language settings; a file without the wanted audio
/// or subtitles is noted in <see cref="IDownloadCheckStore"/> and the notice says what is missing.
/// </remarks>
public sealed class DownloadMonitor(IDownloadService downloads, ILibraryScanner scanner, ISettingsService settings,
                                    IMediaProbe probe, IDownloadCheckStore checks, ILogger<DownloadMonitor> log)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    // Long enough for the folder watcher (8 s of quiet) to notice the new file and scan it in
    private static readonly TimeSpan AnnounceDelay = TimeSpan.FromSeconds(12);

    private readonly DispatcherTimer _timer = new() { Interval = PollInterval };
    private readonly DispatcherTimer _announce = new() { Interval = AnnounceDelay };
    private readonly HashSet<(ArrApp, int)> _seen = [];
    private readonly List<ImportedItem> _toAnnounce = [];
    private DateTime _sinceUtc;
    private bool _checking;
    private string? _lastProblem;

    public void Start()
    {
        _sinceUtc = DateTime.UtcNow;   // only what arrives from now on
        _timer.Tick += async (_, _) => await CheckAsync();
        _timer.Start();
        _announce.Tick += async (_, _) =>
        {
            if (scanner.IsScanning) return;   // try again shortly; the shell also holds notices during a scan
            _announce.Stop();
            await AnnounceAsync();
        };
    }

    private async Task CheckAsync()
    {
        if (_checking || !downloads.AnyConfigured) return;
        _checking = true;
        try
        {
            var imports = await downloads.GetImportsSinceAsync(_sinceUtc.AddMinutes(-1));   // a little overlap for clock drift
            _lastProblem = null;

            var fresh = imports.Where(i => _seen.Add((i.App, i.Id))).ToList();
            if (fresh.Count > 0)
            {
                _sinceUtc = imports.Max(i => i.DateUtc);
                _toAnnounce.AddRange(fresh);
                log.LogInformation("{Count} download(s) were imported by Radarr or Sonarr", fresh.Count);

                // Say so once the title is really in the library: after the watcher's scan, or our own
                if (settings.Current.WatchLibraryFolders) { _announce.Stop(); _announce.Start(); }
                else { await ScanAsync(); await AnnounceAsync(); }
            }
        }
        catch (Exception ex)
        {
            // Radarr or Sonarr not running: fine, try again next time; log each new reason once
            if (ex.Message != _lastProblem) log.LogInformation("Checking for finished downloads failed: {Reason}", ex.Message);
            _lastProblem = ex.Message;
        }
        finally { _checking = false; }
    }

    private async Task AnnounceAsync()
    {
        if (_toAnnounce.Count == 0) return;
        var items = _toAnnounce.ToList();
        _toAnnounce.Clear();

        // A download missing the wanted languages is worth saying instead of the plain "added"
        var problems = await CheckLanguagesAsync(items);
        if (problems.Count > 0)
        {
            WeakReferenceMessenger.Default.Send(new NoticeMessage(problems[0]));
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());   // so an open detail page shows the warning
            return;
        }

        var first = items[0];
        var text = items.Count == 1
            ? $"{Name(first)} was added to your library"
            : $"{Name(first)} and {items.Count - 1} more were added to your library";
        WeakReferenceMessenger.Default.Send(new NoticeMessage(text));
    }

    private static string Name(ImportedItem item) => item.Episode is null ? item.Title : $"{item.Title} {item.Episode}";

    /// <summary>
    /// Probes each new file and compares its tracks (and subtitle files next to it) with the language settings.
    /// Returns a notice for each download that is missing something, and remembers it for the detail pages.
    /// </summary>
    private async Task<List<string>> CheckLanguagesAsync(IReadOnlyList<ImportedItem> items)
    {
        var notices = new List<string>();
        var s = settings.Current;
        foreach (var group in items.Where(i => i.Path is not null && i.DownloadId is not null).GroupBy(i => (i.App, i.DownloadId!)))
        {
            var missing = new List<string>();
            var paths = new List<string>();
            foreach (var item in group)
            {
                MediaTechInfo? info;
                try { info = await probe.ProbeAsync(item.Path!); }
                catch (Exception ex) { log.LogDebug("Probing a new download failed: {Reason}", ex.Message); continue; }
                if (info?.AudioLanguages is not { } audio) continue;

                var subtitles = (info.SubtitleLanguages ?? [])
                    .Concat(SubtitleFinder.FindSidecars(item.Path!).Where(f => !f.Forced).Select(f => f.Language))
                    .ToList();
                var gaps = LanguageCheck.Missing(audio, subtitles, s.DownloadAudio, s.DownloadSubtitleLanguage, item.OriginalLanguage);
                if (gaps.Count == 0) continue;
                missing.AddRange(gaps);
                paths.Add(item.Path!);
            }
            if (missing.Count == 0) continue;

            var first = group.First();
            var title = group.Count() == 1 ? Name(first) : first.Title;
            var distinct = missing.Distinct().ToList();
            await checks.AddAsync(new DownloadCheck(first.App, group.Key.Item2, title, paths, distinct, DateTime.UtcNow));
            notices.Add(LanguageCheck.Notice(title, distinct));
            log.LogInformation("A download arrived without {Missing}", string.Join(" or ", distinct));
        }
        return notices;
    }

    private async Task ScanAsync()
    {
        try { await scanner.ScanAsync(); }
        catch (Exception ex) { log.LogError(ex, "Scan after a download failed"); }
    }
}
