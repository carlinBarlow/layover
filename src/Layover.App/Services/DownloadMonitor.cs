using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.Core.Downloads;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>
/// Notices when Radarr or Sonarr moves a finished download into the library, and says so: "Inception was added to
/// your library". The folder watcher normally scans the new file in by itself; when watching is turned off this
/// starts the scan. Polls Radarr and Sonarr's history every 30 seconds while either is set up.
/// </summary>
public sealed class DownloadMonitor(IDownloadService downloads, ILibraryScanner scanner, ISettingsService settings,
                                    ILogger<DownloadMonitor> log)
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
        _announce.Tick += (_, _) =>
        {
            if (scanner.IsScanning) return;   // try again shortly; the shell also holds notices during a scan
            _announce.Stop();
            Announce();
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
                else { await ScanAsync(); Announce(); }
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

    private void Announce()
    {
        if (_toAnnounce.Count == 0) return;
        var first = _toAnnounce[0];
        var name = first.Episode is null ? first.Title : $"{first.Title} {first.Episode}";
        var text = _toAnnounce.Count == 1
            ? $"{name} was added to your library"
            : $"{name} and {_toAnnounce.Count - 1} more were added to your library";
        _toAnnounce.Clear();
        WeakReferenceMessenger.Default.Send(new NoticeMessage(text));
    }

    private async Task ScanAsync()
    {
        try { await scanner.ScanAsync(); }
        catch (Exception ex) { log.LogError(ex, "Scan after a download failed"); }
    }
}
