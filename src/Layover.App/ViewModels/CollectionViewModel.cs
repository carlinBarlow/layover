using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>One collection: the same poster grid, search and filters as Movies, plus rename, delete and remove.</summary>
public sealed partial class CollectionViewModel(INavigationService navigation, LibraryActions actions, ILibraryReader reader,
                                                ICollectionService collections, IDialogService dialogs,
                                                ILogger<CollectionViewModel> log)
    : LibraryGridViewModel(navigation, actions)
{
    private int _id;
    private string _name = "";
    private IReadOnlyList<PageAction>? _pageActions;

    public override string PageTitle => _name;
    public override string FilterPlaceholder => "Search this collection";
    public override string EmptyGlyph => "\uE8F1";
    public override string EmptyTitle => "Nothing in this collection yet";
    public override string EmptyMessage =>
        "Right click a movie or show and choose Add to collection, or use the ⋯ menu on its page.";
    public override string EmptyActionText => "";
    protected override string ItemNoun => "title";

    public override IReadOnlyList<PageAction> PageActions => _pageActions ??=
    [
        new("Rename collection…", "\uE8AC", RenameCommand),
        new("Delete collection", "\uE74D", DeleteCommand),
    ];

    public override bool CanRemoveItems => true;

    protected override void OnParameter(object? parameter)
    {
        if (parameter is int id) _id = id;
    }

    protected override async Task<IReadOnlyList<PosterCardInfo>> LoadAsync()
    {
        var detail = await reader.GetCollectionAsync(_id);
        SetName(detail?.Name ?? "Collection");
        return detail?.Items ?? [];
    }

    protected override Task OpenAsync(PosterItemViewModel item) => item.Kind == LibraryItemKind.Movie
        ? Navigation.NavigateToAsync<MovieDetailViewModel>(item.Id)
        : Navigation.NavigateToAsync<SeriesDetailViewModel>(item.Id);

    protected override async Task RemoveItemAsync(PosterItemViewModel item)
    {
        await collections.RemoveAsync(_id, item.Kind, item.Id);
        WeakReferenceMessenger.Default.Send(new NoticeMessage($"Removed from {_name}"));
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
    }

    [RelayCommand]
    private async Task Rename()
    {
        if (dialogs.PromptText("Rename collection", "New name", _name, "Rename") is not { } name || name == _name) return;
        try
        {
            await collections.RenameAsync(_id, name);
            SetName(name);
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        }
        catch (InvalidOperationException ex)
        {
            dialogs.ShowError("Couldn't rename it", ex.Message);
        }
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (!dialogs.Confirm("Delete collection",
                $"Delete \"{_name}\"? The movies and shows in it stay in your library.")) return;
        try
        {
            await collections.DeleteAsync(_id);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Deleting collection {Id} failed", _id);
            dialogs.ShowError("Couldn't delete it", "Something went wrong while deleting the collection.");
            return;
        }
        WeakReferenceMessenger.Default.Send(new NoticeMessage($"Deleted {_name}"));
        WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
        await Navigation.NavigateRootAsync<CollectionsViewModel>();
    }

    private void SetName(string name)
    {
        if (name == _name) return;
        _name = name;
        OnPropertyChanged(nameof(PageTitle));
    }
}
