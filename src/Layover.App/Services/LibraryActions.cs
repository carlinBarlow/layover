using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Playback;
using Layover.App.ViewModels;
using System.IO;   // WPF projects leave System.IO out of implicit usings
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>
/// The Flight Queue and collection actions offered from every page's menus: poster cards, wide cards, episode
/// rows and the detail pages. Pages expose this as <c>Actions</c>, so context menus bind to
/// <c>PlacementTarget.Tag.Actions.SomeCommand</c> wherever the card appears.
/// </summary>
public sealed partial class LibraryActions(ICollectionService collections, IDialogService dialogs, INavigationService navigation,
                                           IPlaybackLauncher player, ILibraryDeleteService deletes, IDownloadService downloads,
                                           ILogger<LibraryActions> log)
{
    // ------------------------------------------------------------------ delete from library

    /// <summary>"Delete from library…" on a movie or show poster.</summary>
    [RelayCommand]
    private Task DeleteFromLibrary(PosterItemViewModel? item) =>
        item is null ? Task.CompletedTask : DeleteFromLibraryAsync(item.Kind, item.Id);

    /// <summary>
    /// Says exactly what will go, asks (No is the default), then recycles the files, removes the title and its
    /// watch history, and takes it out of Radarr or Sonarr. From a detail page, goes back once it's done.
    /// </summary>
    public async Task<bool> DeleteFromLibraryAsync(LibraryItemKind kind, int id, bool leavePage = false)
    {
        DeletePreview preview;
        try { preview = await deletes.PreviewAsync(kind, id); }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            dialogs.ShowError("Can't delete this", ex is InvalidOperationException ? ex.Message : "Layover couldn't read its folder.");
            return false;
        }
        if (preview.Problem is { } problem) { dialogs.ShowError("Can't delete this", problem); return false; }
        if (!dialogs.Confirm("Delete from library", ConfirmText(preview))) return false;

        DeleteResult result;
        try { result = await deletes.DeleteAsync(preview); }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Deleting {Kind} {Id} failed", kind, id);
            dialogs.ShowError("Couldn't delete that", "Something went wrong while deleting it. Check the logs for details.");
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
            return false;
        }

        if (!result.Deleted)
        {
            if (result.Message == "Nothing was deleted.") Notify(result.Message);
            else dialogs.ShowError("Couldn't delete that", result.Message);
            return false;
        }
        if (leavePage && navigation.CanGoBack) navigation.GoBack();
        else if (leavePage) await (kind == LibraryItemKind.Movie ? navigation.NavigateRootAsync<MoviesViewModel>() : navigation.NavigateRootAsync<TvShowsViewModel>());
        Notify(result.Message);
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        return true;
    }

    /// <summary>"Delete Inception (2010)? Its folder "Inception (2010)" (3 files, 4.2 GB) goes to the Recycle Bin…"</summary>
    private string ConfirmText(DeletePreview p)
    {
        var plan = p.Plan!;
        var size = $"{ShellViewModel.Count(p.FileCount, "file")}, {DisplayText.FileSize(p.Bytes)}";
        var bin = p.Permanent ? "is deleted permanently" : "goes to the Recycle Bin";
        var what = plan.Paths.Count == 0
            ? "Its files are already gone, so this only removes it from Layover."
            : plan.IsFolder
                ? $"Its folder \"{Path.GetFileName(plan.Paths[0])}\" ({size}) {bin}."
                : $"Its video and the subtitles and extras named after it ({size}) {(p.Permanent ? "are deleted permanently" : "go to the Recycle Bin")}. The rest of the folder stays.";
        var history = p.Kind == LibraryItemKind.Movie ? "Its watch history" : "Watch history for its episodes";
        var lines = new List<string> { $"Delete {p.Title}?", what, $"{history} is removed too, and it leaves any collections and the Flight Queue." };
        var app = p.Kind == LibraryItemKind.Movie ? ArrApp.Radarr : ArrApp.Sonarr;
        if (downloads.IsConfigured(app)) lines.Add($"If {ArrRules.Name(app)} has it, it's removed there too, so it won't download again.");
        if (p.Permanent) lines.Add("This drive has no Recycle Bin, so this can't be undone.");
        return string.Join("\n\n", lines);
    }

    // ------------------------------------------------------------------ flight queue

    /// <summary>A movie poster, a wide card (movie or episode) or an episode row.</summary>
    [RelayCommand]
    private Task AddToFlightQueue(object? item) => Queueable(item) is { } q ? AddToFlightQueueAsync(q.Kind, [q.Id]) : Task.CompletedTask;

    /// <summary>Adds to the end of the queue and says what happened.</summary>
    public async Task AddToFlightQueueAsync(LibraryItemKind kind, IReadOnlyList<int> ids)
    {
        try
        {
            var added = await collections.AddToFlightQueueAsync(kind, ids);
            Notify(added switch
            {
                0 when ids.Count == 1 => "Already in your Flight Queue",
                0 => "Those are already in your Flight Queue",
                1 when ids.Count == 1 => "Added to Flight Queue",
                _ => $"Added {ShellViewModel.Count(added, "episode")} to Flight Queue",
            });
            if (added > 0) WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Adding to the Flight Queue failed");
            dialogs.ShowError("Couldn't add that", "Something went wrong while saving the Flight Queue.");
        }
    }

    [RelayCommand]
    private Task RemoveFromFlightQueue(WideItemViewModel? item) =>
        item is null ? Task.CompletedTask : ChangeQueueAsync(() => collections.RemoveFromFlightQueueAsync(item.Info.Kind, item.Info.Id));

    [RelayCommand]
    private Task MoveEarlier(WideItemViewModel? item) =>
        item is null ? Task.CompletedTask : ChangeQueueAsync(() => collections.MoveInFlightQueueAsync(item.Info.Kind, item.Info.Id, -1));

    [RelayCommand]
    private Task MoveLater(WideItemViewModel? item) =>
        item is null ? Task.CompletedTask : ChangeQueueAsync(() => collections.MoveInFlightQueueAsync(item.Info.Kind, item.Info.Id, 1));

    public Task ClearFlightQueueAsync() => ChangeQueueAsync(collections.ClearFlightQueueAsync);

    private async Task ChangeQueueAsync(Func<Task> change)
    {
        try { await change(); }
        catch (Exception ex) { log.LogWarning(ex, "Changing the Flight Queue failed"); }
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
    }

    // ------------------------------------------------------------------ wide cards (play, go to page)

    [RelayCommand]
    private Task Play(WideItemViewModel? item) => item is null ? Task.CompletedTask : player.PlayAsync(item.MediaKind, item.Info.Id);

    [RelayCommand]
    private Task ShowDetails(WideItemViewModel? item) => item switch
    {
        { Info.Kind: LibraryItemKind.Movie } w => navigation.NavigateToAsync<MovieDetailViewModel>(w.Info.Id),
        { Info.SeriesId: { } seriesId } => navigation.NavigateToAsync<SeriesDetailViewModel>(seriesId),
        _ => Task.CompletedTask,
    };

    // ------------------------------------------------------------------ collections

    /// <summary>"Add to collection…" on a movie or show poster.</summary>
    [RelayCommand]
    private Task EditCollections(PosterItemViewModel? item) =>
        item is null ? Task.CompletedTask : EditCollectionsAsync(item.Kind, item.Id, item.Title);

    /// <summary>Opens the collections dialog for a movie or show and applies the result.</summary>
    public async Task EditCollectionsAsync(LibraryItemKind kind, int id, string title)
    {
        try
        {
            var choices = await collections.GetChoicesAsync(kind, id);
            if (dialogs.ShowCollections(title, choices) is not { } result) return;

            var ids = result.CollectionIds.ToList();
            foreach (var name in result.NewNames)
            {
                try { ids.Add(await collections.CreateAsync(name)); }
                catch (InvalidOperationException ex) { dialogs.ShowError("Couldn't create that collection", ex.Message); }
            }
            await collections.SetMembershipAsync(kind, id, ids);

            var before = choices.Count(c => c.Contains);
            Notify(ids.Count == 0 ? (before > 0 ? "Removed from collections" : "Not in any collection")
                 : ids.Count == 1 ? "Saved to 1 collection" : $"Saved to {ids.Count} collections");
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Saving collections failed");
            dialogs.ShowError("Couldn't save that", "Something went wrong while saving your collections.");
        }
    }

    // ------------------------------------------------------------------ helpers

    private static (LibraryItemKind Kind, int Id)? Queueable(object? item) => item switch
    {
        PosterItemViewModel { Kind: LibraryItemKind.Movie } p => (LibraryItemKind.Movie, p.Id),
        WideItemViewModel w when w.Info.Kind is LibraryItemKind.Movie or LibraryItemKind.Episode => (w.Info.Kind, w.Info.Id),
        EpisodeItemViewModel e => (LibraryItemKind.Episode, e.Info.Id),
        _ => null,
    };

    private static void Notify(string text) => WeakReferenceMessenger.Default.Send(new NoticeMessage(text));
}
