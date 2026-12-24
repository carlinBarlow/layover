using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Services;
using Layover.Core.Downloads;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels.Items;

/// <summary>One download that arrived without the wanted languages, with what can be done about it.</summary>
public partial class DownloadCheckRowViewModel(DownloadCheck check, DownloadChecksViewModel owner) : ObservableObject
{
    public DownloadCheck Check { get; } = check;

    /// <summary>"Frieren S01E01 arrived without English subtitles."</summary>
    public string Text => LanguageCheck.Notice(Check.Title, Check.Missing) + ".";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindAnotherCommand), nameof(DismissCommand))]
    private bool _isBusy;

    private bool IsIdle() => !IsBusy;

    /// <summary>Opens the folder with the file picked out, to drop a subtitle file next to it.</summary>
    [RelayCommand]
    private void AddSubtitleFile() => owner.OpenFolder(this);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task FindAnother() => owner.FindAnotherAsync(this);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task Dismiss() => owner.DismissAsync(this);
}

/// <summary>
/// The language warnings on a movie or show page: downloads the check after import found without the audio or
/// subtitles chosen in Settings. Each offers a folder to add a subtitle file to, or another release.
/// </summary>
public partial class DownloadChecksViewModel(IDownloadCheckStore store, IDownloadService downloads, IDialogService dialogs,
                                             ILibraryScanner scanner, ILogger log)
    : ObservableObject
{
    public ObservableCollection<DownloadCheckRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    private bool _hasRows;

    /// <summary>Shows the checks for this page's files: a movie's file, or anything inside a show's folder.</summary>
    public async Task LoadAsync(Func<DownloadCheck, bool> belongs)
    {
        IReadOnlyList<DownloadCheck> all;
        try { all = await store.GetAllAsync(); }
        catch (Exception ex) { log.LogDebug("Reading download checks failed: {Reason}", ex.Message); return; }

        var mine = all.Where(belongs).OrderBy(c => c.Title, StringComparer.CurrentCulture).ToList();
        if (mine.Select(c => c.DownloadId).SequenceEqual(Rows.Select(r => r.Check.DownloadId))) return;   // keep busy rows as they are
        Rows.Clear();
        foreach (var check in mine) Rows.Add(new DownloadCheckRowViewModel(check, this));
        HasRows = Rows.Count > 0;
    }

    /// <summary>True when the path is the file, or inside the folder.</summary>
    public static bool IsInside(string path, string folder) =>
        path.StartsWith(folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal void OpenFolder(DownloadCheckRowViewModel row)
    {
        var file = row.Check.Paths.FirstOrDefault(File.Exists);
        if (file is null)
        {
            dialogs.ShowError("Can't find the file", "The file isn't there any more. It may have been replaced or moved.");
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
    }

    internal async Task FindAnotherAsync(DownloadCheckRowViewModel row)
    {
        var app = ArrRules.Name(row.Check.App);
        var files = row.Check.Paths.Count == 1 ? "file" : $"{row.Check.Paths.Count} files";
        if (!dialogs.Confirm("Find another release",
                $"Delete the downloaded {files} for {row.Check.Title} and have {app} look for a different release?\n\n" +
                $"{app} remembers this release as unwanted, so it won't pick it again. Until a new one arrives, " +
                "it isn't in your library.")) return;

        row.IsBusy = true;
        try
        {
            var outcome = await downloads.ReplaceDownloadAsync(row.Check.App, row.Check.DownloadId);
            if (!outcome.Ok)
            {
                dialogs.ShowError("Couldn't find another release", outcome.Message);
                return;
            }
            await store.RemoveAsync(row.Check.DownloadId);
            Remove(row);
            WeakReferenceMessenger.Default.Send(new NoticeMessage(outcome.Message));
            if (!scanner.IsScanning) _ = ScanAsync();   // the deleted files leave the library
        }
        catch (ArrException ex)
        {
            log.LogInformation("Replacing a download failed: {Reason}", ex.Message);
            dialogs.ShowError("Couldn't find another release", ex.Message);
        }
        finally { row.IsBusy = false; }
    }

    internal async Task DismissAsync(DownloadCheckRowViewModel row)
    {
        await store.RemoveAsync(row.Check.DownloadId);
        Remove(row);
    }

    private async Task ScanAsync()
    {
        try { await scanner.ScanAsync(); }
        catch (Exception ex) { log.LogWarning(ex, "Scan after replacing a download failed"); }
    }

    private void Remove(DownloadCheckRowViewModel row)
    {
        Rows.Remove(row);
        HasRows = Rows.Count > 0;
    }
}
