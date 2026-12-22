using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Playback;
using Layover.App.ViewModels;
using Layover.App.ViewModels.Items;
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
                                           IPlaybackLauncher player, ILogger<LibraryActions> log)
{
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
