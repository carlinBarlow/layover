namespace Layover.App.Messages;

/// <summary>
/// Sent on the UI thread through WeakReferenceMessenger.Default when the library's contents changed: after a scan
/// finishes, and again after TMDB details and posters arrive. Pages register for it to reload; the messenger holds
/// them weakly, so pages that were navigated away from are not kept alive.
/// </summary>
public sealed record LibraryChangedMessage;
