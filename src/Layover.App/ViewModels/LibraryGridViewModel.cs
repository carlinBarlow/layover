using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.ViewModels.Items;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

/// <summary>A sort choice shown as a chip above the grid.</summary>
public sealed record SortOption(string Label, IComparer Comparer)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Movies and TV Shows pages: a poster grid with a filter box and sort chips. Everything is loaded once and
/// filtered and sorted in memory through a <see cref="ListCollectionView"/>, so typing never queries the database.
/// </summary>
public abstract partial class LibraryGridViewModel : ObservableObject, INavigationAware
{
    private static readonly CompareInfo Compare = CultureInfo.CurrentCulture.CompareInfo;

    protected LibraryGridViewModel(INavigationService navigation)
    {
        Navigation = navigation;
        SortOptions =
        [
            new("Title", Comparer((a, b) => CompareTitles(a, b))),
            new("Recently added", Comparer((a, b) => b.Info.DateAddedUtc.CompareTo(a.Info.DateAddedUtc))),
            new("Year", Comparer((a, b) => Nullable.Compare(b.Info.Year, a.Info.Year))),
            new("Rating", Comparer((a, b) => Nullable.Compare(b.Info.Rating, a.Info.Rating))),
        ];
        ItemsView = new ListCollectionView(Items) { Filter = MatchesFilter };
        Sort = SortOptions[0];   // sets ItemsView.CustomSort through OnSortChanged

        WeakReferenceMessenger.Default.Register<LibraryGridViewModel, LibraryChangedMessage>(
            this, static (vm, msg) => { _ = vm.LoadItemsAsync(); });
    }

    protected INavigationService Navigation { get; }

    public BulkObservableCollection<PosterItemViewModel> Items { get; } = [];
    public ListCollectionView ItemsView { get; }
    public IReadOnlyList<SortOption> SortOptions { get; }

    [ObservableProperty]
    private SortOption _sort = null!;

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyLibrary), nameof(ShowGrid))]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoMatches), nameof(CountText))]
    private int _visibleCount;

    public bool HasItems => Items.Count > 0;
    public bool ShowEmptyLibrary => IsLoaded && !HasItems;
    public bool ShowGrid => HasItems;
    public bool ShowNoMatches => HasItems && VisibleCount == 0;

    /// <summary>"3 movies", or "1 of 3 movies" while filtering.</summary>
    public string CountText => !HasItems ? ""
        : VisibleCount == Items.Count ? ShellViewModel.Count(Items.Count, ItemNoun)
        : $"{VisibleCount} of {ShellViewModel.Count(Items.Count, ItemNoun)}";

    public abstract string PageTitle { get; }
    public abstract string FilterPlaceholder { get; }
    public abstract string EmptyGlyph { get; }
    public abstract string EmptyTitle { get; }
    public abstract string EmptyMessage { get; }
    protected abstract string ItemNoun { get; }

    protected abstract Task<IReadOnlyList<PosterCardInfo>> LoadAsync();
    protected abstract Task OpenAsync(PosterItemViewModel item);

    public Task OnNavigatedToAsync(object? parameter) => LoadItemsAsync();

    private async Task LoadItemsAsync()
    {
        var cards = await LoadAsync();

        // One Reset for the whole batch, so the view sorts once instead of placing each item individually
        Items.ReplaceAll(cards.Select(card => new PosterItemViewModel(card)));

        IsLoaded = true;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(ShowEmptyLibrary));
        OnPropertyChanged(nameof(ShowGrid));
        UpdateVisibleCount();
    }

    [RelayCommand]
    private Task Open(object? item) => item is PosterItemViewModel poster ? OpenAsync(poster) : Task.CompletedTask;

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    partial void OnFilterChanged(string value)
    {
        ItemsView.Refresh();
        UpdateVisibleCount();
    }

    partial void OnSortChanged(SortOption value)
    {
        if (value is not null) ItemsView.CustomSort = value.Comparer;
    }

    private void UpdateVisibleCount()
    {
        VisibleCount = ItemsView.Count;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ShowNoMatches));
    }

    /// <summary>Case and accent insensitive: "amelie" finds "Amélie".</summary>
    private bool MatchesFilter(object item) =>
        string.IsNullOrWhiteSpace(Filter)
        || (item is PosterItemViewModel p
            && Compare.IndexOf(p.Title, Filter.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    private static int CompareTitles(PosterItemViewModel a, PosterItemViewModel b) =>
        string.Compare(a.Info.SortTitle, b.Info.SortTitle, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Wraps a comparison and breaks ties by title, so equal years or ratings still list in order.</summary>
    private static IComparer Comparer(Comparison<PosterItemViewModel> primary) =>
        Comparer<object>.Create((x, y) =>
        {
            var (a, b) = ((PosterItemViewModel)x!, (PosterItemViewModel)y!);
            var result = primary(a, b);
            return result != 0 ? result : CompareTitles(a, b);
        });
}
