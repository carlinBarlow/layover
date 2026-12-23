using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Services;
using Layover.App.ViewModels;
using Layover.App.Views;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Layover.App.Playback;

/// <summary>Everything the player needs to start one movie or episode.</summary>
/// <param name="StartMs">Where to begin: the resume point, or 0.</param>
/// <param name="Subtitles">Subtitle files next to the video, plus the one loaded by hand last time if it still exists.</param>
public sealed record PlaybackRequest(PlayableInfo Item, long StartMs, PlaybackState State, IReadOnlyList<SubtitleFileInfo> Subtitles);

/// <summary>A request, or why there can't be one ("The file wasn't found...").</summary>
public sealed record PlaybackPreparation(PlaybackRequest? Request, string? Error);

/// <summary>Looks up an item, checks its file is there, and works out where to start. Used by the launcher and by
/// the player itself when it moves on to the next episode.</summary>
public interface IPlaybackPreparer
{
    /// <param name="fromStart">Ignore the saved position ("Start over").</param>
    Task<PlaybackPreparation> PrepareAsync(MediaKind kind, int id, bool fromStart = false);
}

public sealed class PlaybackPreparer(ILibraryReader reader, IPlaybackStateService playback) : IPlaybackPreparer
{
    public async Task<PlaybackPreparation> PrepareAsync(MediaKind kind, int id, bool fromStart = false)
    {
        var item = await reader.GetPlayableAsync(kind, id);
        if (item is null) return new(null, "It's no longer in your library.");

        var state = await playback.GetAsync(kind, id);

        // Off the UI thread: touching a disconnected or sleeping drive can take a few seconds
        var (exists, subtitles) = await Task.Run(() => File.Exists(item.FilePath)
            ? (true, SubtitleFiles(item.FilePath, state.ExternalSubtitlePath))
            : (false, []));
        if (!exists)
        {
            return new(null, item.IsUnavailable
                ? "This file is on a drive that isn't connected. Plug the drive in and try again."
                : "The file wasn't found. It may have been moved, renamed or deleted; the next library scan will catch up.");
        }

        return new(new PlaybackRequest(item, PlaybackRules.StartPosition(state, fromStart), state, subtitles), null);
    }

    /// <summary>The subtitle files next to the video, plus the one chosen last time if it lives elsewhere.</summary>
    private static List<SubtitleFileInfo> SubtitleFiles(string videoPath, string? savedSubtitlePath)
    {
        var files = SubtitleFinder.FindSidecars(videoPath).ToList();
        if (savedSubtitlePath is not null && File.Exists(savedSubtitlePath) &&
            !files.Any(f => string.Equals(f.Path, savedSubtitlePath, StringComparison.OrdinalIgnoreCase)))
        {
            files.Add(SubtitleFinder.Match(videoPath, savedSubtitlePath) ?? new SubtitleFileInfo(savedSubtitlePath, null, false, false));
        }
        return files;
    }
}

/// <summary>Opens movies and episodes in the player window. One player at a time.</summary>
public interface IPlaybackLauncher
{
    /// <param name="fromStart">Ignore the saved position ("Start over").</param>
    Task PlayAsync(MediaKind kind, int id, bool fromStart = false);

    /// <summary>Plays a trailer or featurette from the start, without saving progress.</summary>
    /// <param name="subtitle">Shown under the title, e.g. "Trailer".</param>
    Task PlayExtraAsync(string filePath, string title, string? subtitle);

    bool IsPlayerOpen { get; }

    /// <summary>Brings the player to the front, out of the mini player if it's in it.</summary>
    void ShowFullPlayer();

    /// <summary>Closes the player (saving progress first). Completes when it has closed.</summary>
    Task CloseAsync();
}

public sealed class PlaybackLauncher(IServiceProvider services, IPlaybackPreparer preparer, IDialogService dialogs,
                                     ILogger<PlaybackLauncher> log) : IPlaybackLauncher
{
    private PlayerWindow? _window;

    public bool IsPlayerOpen => _window is not null;

    public void ShowFullPlayer() => _window?.ShowFullPlayer();

    public async Task PlayAsync(MediaKind kind, int id, bool fromStart = false)
    {
        var prepared = await preparer.PrepareAsync(kind, id, fromStart);
        if (prepared.Request is not { } request)
        {
            dialogs.ShowError("Can't play this", prepared.Error ?? "");
            return;
        }

        await OpenAsync(request);
        log.LogDebug("Opened the player for {Kind} {Id}", kind, id);
    }

    public async Task PlayExtraAsync(string filePath, string title, string? subtitle)
    {
        var subtitles = await Task.Run(() => File.Exists(filePath) ? SubtitleFinder.FindSidecars(filePath).ToList() : null);
        if (subtitles is null)
        {
            dialogs.ShowError("Can't play this", "The file wasn't found. It may have been moved, renamed or deleted.");
            return;
        }
        var item = new PlayableInfo(MediaKind.Movie, 0, filePath, title, subtitle, IsUnavailable: false, IsExtra: true);
        await OpenAsync(new PlaybackRequest(item, 0, new PlaybackState(), subtitles));
        log.LogDebug("Opened the player for extra {Path}", filePath);
    }

    private async Task OpenAsync(PlaybackRequest request)
    {
        await CloseAsync();
        var vm = services.GetRequiredService<PlayerViewModel>();
        vm.Load(request);

        var window = new PlayerWindow(vm, services.GetRequiredService<ISettingsService>()) { Owner = Application.Current.MainWindow };
        window.Closed += (_, _) =>
        {
            if (_window == window) _window = null;
            // Progress bars, Resume buttons and Continue Watching all read the saved state: reload them
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        };
        _window = window;
        window.Show();
    }

    public Task CloseAsync() => _window?.CloseAndWaitAsync() ?? Task.CompletedTask;
}
