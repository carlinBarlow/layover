using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>
/// Notices library drives being plugged in or pulled out while the app runs: polls every 10 seconds, and checks
/// shortly after Windows reports a device change. Pages reload when anything changes, and a library that comes
/// back is scanned, since files may have been added while it was away.
/// </summary>
public sealed class DriveMonitor(ILibraryFolderService folders, ILibraryScanner scanner, ILogger<DriveMonitor> log) : IDisposable
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _checking = new(1, 1);
    private DispatcherTimer? _soon;

    /// <summary>Checks now, then every 10 seconds until the app exits.</summary>
    public void Start() => _ = PollAsync(_stop.Token);

    /// <summary>Checks in a moment. A drive raises several device messages while it mounts, so they're batched.</summary>
    public void CheckSoon()
    {
        _soon ??= CreateSoonTimer();
        _soon.Stop();
        _soon.Start();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _soon?.Stop();
    }

    private DispatcherTimer CreateSoonTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) => { timer.Stop(); _ = CheckAsync(_stop.Token); };
        return timer;
    }

    private async Task PollAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(PollInterval);
            do { await CheckAsync(ct); } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) { }
    }

    private async Task CheckAsync(CancellationToken ct)
    {
        if (!await _checking.WaitAsync(0, ct)) return;   // a slow check is still running
        try
        {
            var change = await folders.RefreshAvailabilityAsync(ct);
            if (!change.Any) return;

            foreach (var path in change.Connected) log.LogInformation("Library connected: {Path}", path);
            foreach (var path in change.Disconnected) log.LogInformation("Library disconnected: {Path}", path);

            // Handlers update bound collections, so send from the UI thread
            Application.Current?.Dispatcher.BeginInvoke(() => WeakReferenceMessenger.Default.Send(new LibraryChangedMessage()));
            if (change.Connected.Count > 0) _ = ScanAsync();   // the shell's pill shows its progress
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { log.LogWarning(ex, "Checking library drives failed"); }
        finally { _checking.Release(); }
    }

    private async Task ScanAsync()
    {
        try { await scanner.ScanAsync(); }
        catch (Exception ex) { log.LogError(ex, "Scan after a drive came back failed"); }
    }
}
