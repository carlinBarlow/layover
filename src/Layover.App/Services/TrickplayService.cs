using Layover.App.Interop;
using Layover.App.Playback;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Playback;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>"Previews ready for 31 of 40 titles", with what it's working on.</summary>
public sealed record TrickplayStatus(int Ready, int Total, string? Working, string? WaitingFor);

/// <summary>
/// Works through the library making seek bar previews, one title at a time on a low priority thread, Flight
/// Queue first, then newest first. It only runs while plugged in and while nothing is playing, and stops the
/// moment either changes (the half made title is thrown away and done again later).
/// </summary>
public sealed class TrickplayService(ILibraryReader reader, TrickplayStore store, TrickplayGenerator generator,
                                     IPlaybackLauncher player, ISettingsService settings, ILibraryScanner scanner,
                                     ILogger<TrickplayService> log) : IDisposable
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(60);

    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly HashSet<(MediaKind, int, long)> _failed = [];   // not retried until the file changes or the app restarts

    public TrickplayStatus Status { get; private set; } = new(0, 0, null, null);

    /// <summary>Raised on a background thread when <see cref="Status"/> changes.</summary>
    public event EventHandler? StatusChanged;

    public void Start()
    {
        scanner.ScanCompleted += (_, _) => Wake();
        _ = Task.Run(() => LoopAsync(_stop.Token));
    }

    /// <summary>Checks again now: after a scan, the setting being switched on, or previews being deleted.</summary>
    public void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }   // already woken
    }

    public void Dispose()
    {
        _stop.Cancel();
        Wake();
    }

    /// <summary>Why it isn't working right now, or null when it can.</summary>
    private string? Blocker()
    {
        if (!settings.Current.SeekPreviews) return "Turned off";
        if (player.IsPlayerOpen) return "Paused while something plays";
        if (!PowerStatus.IsPluggedIn()) return "Waiting for the charger";
        if (scanner.IsScanning) return "Waiting for the scan to finish";
        return null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(StartDelay, ct);
            while (!ct.IsCancellationRequested)
            {
                var files = await reader.GetMediaFilesAsync(ct);
                var keep = files.Select(f => TrickplayStore.Key(f.Kind, f.Id)).ToHashSet();
                if (store.RemoveExcept(keep) is > 0 and var removed) log.LogInformation("Removed {Count} old seek preview sets", removed);

                var done = files.Where(f => store.Load(f.Kind, f.Id)?.Matches(f.FileSize, f.FileModifiedUtc) == true).ToHashSet();
                var todo = files
                    .Where(f => f.IsAvailable && !done.Contains(f) && !_failed.Contains((f.Kind, f.Id, f.FileSize)))
                    .OrderByDescending(f => f.InFlightQueue).ThenByDescending(f => f.DateAddedUtc)
                    .ToList();
                var ready = done.Count;

                var blocker = Blocker();
                if (todo.Count == 0 || blocker is not null)
                {
                    Publish(new TrickplayStatus(ready, files.Count, null, todo.Count == 0 ? null : blocker));
                    await WaitAsync(IdleCheck, ct);
                    continue;
                }

                var next = todo[0];
                Publish(new TrickplayStatus(ready, files.Count, System.IO.Path.GetFileName(next.FilePath), null));
                if (!await RunAsync(next, ct) && Blocker() is null)
                    _failed.Add((next.Kind, next.Id, next.FileSize));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            log.LogError(ex, "Seek preview work stopped");
        }
    }

    /// <summary>Generates on its own low priority thread, cancelled if playback starts or the charger is pulled.</summary>
    private async Task<bool> RunAsync(MediaFileInfo file, CancellationToken ct)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(generator.Generate(file, work.Token)); }
            catch (Exception ex) { done.SetException(ex); }
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "Seek previews",
        };
        thread.SetApartmentState(ApartmentState.STA);   // WPF's JPEG encoder is happiest on an STA thread
        thread.Start();

        while (!done.Task.IsCompleted)
        {
            await Task.WhenAny(done.Task, Task.Delay(1000, ct));
            if (!done.Task.IsCompleted && Blocker() is { } reason)
            {
                log.LogInformation("Seek previews paused: {Reason}", reason);
                work.Cancel();
                break;
            }
        }
        return await done.Task;
    }

    private async Task WaitAsync(TimeSpan timeout, CancellationToken ct)
    {
        try { await _wake.WaitAsync(timeout, ct); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    private void Publish(TrickplayStatus status)
    {
        if (status == Status) return;
        Status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
