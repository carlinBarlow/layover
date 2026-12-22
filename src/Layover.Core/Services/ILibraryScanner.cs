namespace Layover.Core.Services;

/// <summary>
/// Reads every library folder into the database: new files are added (MetadataStatus Pending), changed
/// files updated, and files that disappeared flagged IsMissing. It never touches the network; metadata
/// lookups run after a scan (Phase 7). A single shared instance, so any page can start a scan and the
/// shell shows its progress.
/// </summary>
public interface ILibraryScanner
{
    bool IsScanning { get; }

    /// <summary>Raised from a background thread as the scan advances.</summary>
    event EventHandler<ScanProgress>? ProgressChanged;

    /// <summary>
    /// Raised from a background thread when a scan ends: with its summary, or null if it failed or was cancelled.
    /// </summary>
    event EventHandler<ScanSummary?>? ScanCompleted;

    /// <summary>Scans all library folders. Returns null without scanning if a scan is already running.</summary>
    Task<ScanSummary?> ScanAsync(CancellationToken ct = default);
}

/// <param name="Stage">What is happening, e.g. "Scanning Movies".</param>
/// <param name="Total">0 when not known yet.</param>
/// <param name="CurrentItem">The file or folder being processed, if any.</param>
public record ScanProgress(string Stage, int Done, int Total, string? CurrentItem);

/// <param name="Updated">Existing items whose file changed size or date, or that came back after being missing.</param>
/// <param name="Missing">Items newly flagged missing because their file is gone.</param>
/// <param name="Unparsed">Video files in TV libraries with no SxxEyy episode number; they are skipped.</param>
/// <param name="UnavailableLibraries">Library folders that could not be found (e.g. drive unplugged).</param>
/// <param name="FailedLibraries">Library folders whose scan hit an unexpected error (see the log).</param>
public record ScanSummary(
    int MoviesAdded,
    int EpisodesAdded,
    int Updated,
    int Missing,
    int Unparsed,
    int UnavailableLibraries,
    int FailedLibraries,
    TimeSpan Duration)
{
    public bool HasChanges => MoviesAdded + EpisodesAdded + Updated + Missing > 0;
}
