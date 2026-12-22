using Layover.Core.Services;

namespace Layover.App.Messages;

/// <summary>
/// Sent on the UI thread through WeakReferenceMessenger.Default when a library scan finishes.
/// <paramref name="Summary"/> is null if the scan failed or was cancelled. Pages register for it to reload;
/// the messenger holds them weakly, so pages that were navigated away from are not kept alive.
/// </summary>
public record LibraryScanCompletedMessage(ScanSummary? Summary);
