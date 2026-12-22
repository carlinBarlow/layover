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

/// <summary>Opens movies and episodes in the player window. One player at a time.</summary>
public interface IPlaybackLauncher
{
    /// <param name="fromStart">Ignore the saved position ("Start over").</param>
    Task PlayAsync(MediaKind kind, int id, bool fromStart = false);

    bool IsPlayerOpen { get; }

    /// <summary>Closes the player (saving progress first). Completes when it has closed.</summary>
    Task CloseAsync();
}

public sealed class PlaybackLauncher(IServiceProvider services, ILibraryReader reader, IPlaybackStateService playback,
                                     IDialogService dialogs, ILogger<PlaybackLauncher> log) : IPlaybackLauncher
{
    private PlayerWindow? _window;

    public bool IsPlayerOpen => _window is not null;

    public async Task PlayAsync(MediaKind kind, int id, bool fromStart = false)
    {
        var item = await reader.GetPlayableAsync(kind, id);
        if (item is null)
        {
            dialogs.ShowError("Can't play this", "It's no longer in your library.");
            return;
        }

        var state = await playback.GetAsync(kind, id);

        // Off the UI thread: touching a disconnected or sleeping drive can take a few seconds
        var (exists, subtitles) = await Task.Run(() => File.Exists(item.FilePath)
            ? (true, SubtitleFiles(item.FilePath, state.ExternalSubtitlePath))
            : (false, []));
        if (!exists)
        {
            dialogs.ShowError("Can't play this", item.IsUnavailable
                ? "This file is on a drive that isn't connected. Plug the drive in and try again."
                : "The file wasn't found. It may have been moved, renamed or deleted; the next library scan will catch up.");
            return;
        }

        var start = PlaybackRules.StartPosition(state, fromStart);

        await CloseAsync();
        var vm = services.GetRequiredService<PlayerViewModel>();
        vm.Load(item, start, state, subtitles);

        var window = new PlayerWindow(vm) { Owner = Application.Current.MainWindow };
        window.Closed += (_, _) =>
        {
            if (_window == window) _window = null;
            // Progress bars, Resume buttons and Continue Watching all read the saved state: reload them
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        };
        _window = window;
        window.Show();
        log.LogDebug("Opened the player for {Kind} {Id}", kind, id);
    }

    public Task CloseAsync() => _window?.CloseAndWaitAsync() ?? Task.CompletedTask;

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
