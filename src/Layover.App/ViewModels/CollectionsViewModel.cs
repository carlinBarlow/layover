using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Playback;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

/// <summary>A collection on the Collections page: name, count and a cover made of its posters.</summary>
public sealed class CollectionCardViewModel(CollectionCardInfo info)
{
    public int Id => info.Id;
    public string Name => info.Name;
    public string CountText => ShellViewModel.Count(info.ItemCount, "title");

    /// <summary>One poster fills the cover; two or more make a 2 x 2 mosaic (empty tiles stay dark).</summary>
    public bool HasSinglePoster => info.PosterPaths.Count == 1;
    public bool HasMosaic => info.PosterPaths.Count > 1;
    public string? Poster1 => info.PosterPaths.ElementAtOrDefault(0);
    public string? Poster2 => info.PosterPaths.ElementAtOrDefault(1);
    public string? Poster3 => info.PosterPaths.ElementAtOrDefault(2);
    public string? Poster4 => info.PosterPaths.ElementAtOrDefault(3);
}

/// <summary>The Collections page: the Flight Queue first, then the user's own collections.</summary>
public sealed partial class CollectionsViewModel : ObservableObject, INavigationAware
{
    private readonly ILibraryReader _reader;
    private readonly INavigationService _navigation;
    private readonly ICollectionService _collections;
    private readonly IDialogService _dialogs;
    private readonly IPlaybackLauncher _player;

    public CollectionsViewModel(ILibraryReader reader, INavigationService navigation, ICollectionService collections,
                                IDialogService dialogs, IPlaybackLauncher player, LibraryActions actions)
    {
        _reader = reader;
        _navigation = navigation;
        _collections = collections;
        _dialogs = dialogs;
        _player = player;
        Actions = actions;
        WeakReferenceMessenger.Default.Register<CollectionsViewModel, LibraryChangedMessage>(this, static (vm, msg) => { _ = vm.LoadAsync(); });
    }

    /// <summary>The queue cards' menu: play, reorder, remove.</summary>
    public LibraryActions Actions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQueue))]
    [NotifyCanExecuteChangedFor(nameof(PlayQueueCommand), nameof(ClearQueueCommand))]
    private IReadOnlyList<WideItemViewModel> _queue = [];

    /// <summary>"3 items · about 4h 10m to watch", the length of the trip it covers.</summary>
    [ObservableProperty]
    private string _queueSummary = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCollections))]
    private IReadOnlyList<CollectionCardViewModel> _collectionCards = [];

    public bool HasQueue => Queue.Count > 0;
    public bool HasCollections => CollectionCards.Count > 0;

    public Task OnNavigatedToAsync(object? parameter) => LoadAsync();

    private async Task LoadAsync()
    {
        var queue = await _reader.GetFlightQueueAsync();
        Queue = queue.Items.Select(c => new WideItemViewModel(c)).ToList();
        QueueSummary = QueueSummaryText(queue.Items.Count, queue.MinutesLeft);
        CollectionCards = (await _reader.GetCollectionsAsync()).Select(c => new CollectionCardViewModel(c)).ToList();
    }

    internal static string QueueSummaryText(int count, int minutes) =>
        count == 0 ? "" : DisplayText.JoinParts(
            ShellViewModel.Count(count, "item"),
            minutes > 0 ? $"about {DisplayText.Runtime(minutes)} to watch" : null);

    /// <summary>Plays the first item; the queue then works down as things are finished.</summary>
    [RelayCommand(CanExecute = nameof(HasQueue))]
    private Task PlayQueue() => Queue.Count > 0 ? _player.PlayAsync(Queue[0].MediaKind, Queue[0].Info.Id) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasQueue))]
    private async Task ClearQueue()
    {
        if (!_dialogs.Confirm("Clear Flight Queue", "Remove everything from the Flight Queue? Nothing is deleted from your library.")) return;
        await Actions.ClearFlightQueueAsync();
    }

    [RelayCommand]
    private async Task NewCollection()
    {
        if (_dialogs.PromptText("New collection", "Name the collection", "", "Create") is not { } name) return;
        try
        {
            var id = await _collections.CreateAsync(name);
            WeakReferenceMessenger.Default.Send(new LibraryChangedMessage());
            await _navigation.NavigateToAsync<CollectionViewModel>(id);
        }
        catch (InvalidOperationException ex)
        {
            _dialogs.ShowError("Couldn't create that collection", ex.Message);
        }
    }

    [RelayCommand]
    private Task OpenCollection(CollectionCardViewModel? card) =>
        card is null ? Task.CompletedTask : _navigation.NavigateToAsync<CollectionViewModel>(card.Id);
}
