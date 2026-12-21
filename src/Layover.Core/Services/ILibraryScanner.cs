namespace Layover.Core.Services;

public interface ILibraryScanner
{
    bool IsScanning { get; }

    /// <summary>Raised after a scan has written its changes, so pages can reload.</summary>
    event EventHandler? LibraryChanged;

    /// <summary>Scans every library folder, then fetches metadata for new items. Returns immediately if a scan is running.</summary>
    Task ScanAsync(IProgress<ScanProgress>? progress, CancellationToken ct);
}

/// <param name="Stage">What is happening, e.g. "Scanning Movies" or "Fetching metadata".</param>
/// <param name="CurrentItem">The file or title being processed, if any.</param>
public record ScanProgress(string Stage, int Done, int Total, string? CurrentItem);
