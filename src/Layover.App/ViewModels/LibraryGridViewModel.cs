using System.Collections;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

/// <summary>A sort choice shown as a chip above the grid.</summary>
public sealed record SortOption(string Label, IComparer Comparer)
{
    public override string ToString() => Label;
}

/// <summary>One entry in a filter drop down ("All genres", "Drama", "1990s").</summary>
public sealed record FilterOption<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>An entry in a page's ⋯ menu ("Rename collection…").</summary>
public sealed record PageAction(string Label, string Glyph, ICommand Command);

/// <summary>
/// The Movies, TV Shows and collection pages: a poster grid with a search box, filters and sort chips. Everything is
/// loaded once and filtered and sorted in memory through a <see cref="ListCollectionView"/>, so typing never
/// queries the database.
/// </summary>
public abstract partial class LibraryGridViewModel : ObservableObject, INavigationAware
{
    private static readonly CompareInfo Compare = CultureInfo.CurrentCulture.CompareInfo;

    protected LibraryGridViewModel(INavigationService navigation, LibraryActions actions)
    {
        Navigation = navigation;
        Actions = actions;
        SortOptions =
        [
            new("Title", Comparer((a, b) => CompareTitles(a, b))),
            new("Recently added", Comparer((a, b) => b.Info.DateAddedUtc.CompareTo(a.Info.DateAddedUtc))),
            new("Year", Comparer((a, b) => Nullable.Compare(b.Info.Year, a.Info.Year))),
            new("Rating", Comparer((a, b) => Nullable.Compare(b.Info.Rating, a.Info.Rating))),
            // Never played sorts last (null is smallest, and this sorts newest first)
            new("Last watched", Comparer((a, b) => Nullable.Compare(b.Info.LastPlayedUtc, a.Info.LastPlayedUtc))),
        ];
        WatchedOptions =
        [
            new("Watched or not", WatchedFilter.All),
            new("Unwatched", WatchedFilter.Unwatched),
            new("In progress", WatchedFilter.InProgress),
            new("Watched", WatchedFilter.Watched),
        ];
        _selectedWatched = WatchedOptions[0];
        _selectedGenre = GenreOptions[0];
        _selectedDecade = DecadeOptions[0];
        ItemsView = new ListCollectionView(Items) { Filter = MatchesFilter };
        Sort = SortOptions[0];   // sets ItemsView.CustomSort through OnSortChanged

        WeakReferenceMessenger.Default.Register<LibraryGridViewModel, LibraryChangedMessage>(
            this, static (vm, msg) => { _ = vm.LoadItemsAsync(); });
    }

    protected INavigationService Navigation { get; }

    /// <summary>Flight Queue and collection actions for the poster cards' right click menu.</summary>
    public LibraryActions Actions { get; }

    // ------------------------------------------------------------------ filters

    public ObservableCollection<FilterOption<string?>> GenreOptions { get; } = [new("All genres", null)];
    public ObservableCollection<FilterOption<int?>> DecadeOptions { get; } = [new("Any year", null)];
    public IReadOnlyList<FilterOption<WatchedFilter>> WatchedOptions { get; }

    [ObservableProperty]
    private FilterOption<string?> _selectedGenre;

    [ObservableProperty]
    private FilterOption<int?> _selectedDecade;

    [ObservableProperty]
    private FilterOption<WatchedFilter> _selectedWatched;

    public bool HasActiveFilters => SelectedGenre?.Value is not null || SelectedDecade?.Value is not null
                                    || SelectedWatched?.Value is not (null or WatchedFilter.All);

    /// <summary>The genre drop down only when there's something to choose (no TMDB details means no genres).</summary>
    public bool HasGenres => GenreOptions.Count > 1;

    partial void OnSelectedGenreChanged(FilterOption<string?> value) => FiltersChanged();
    partial void OnSelectedDecadeChanged(FilterOption<int?> value) => FiltersChanged();
    partial void OnSelectedWatchedChanged(FilterOption<WatchedFilter> value) => FiltersChanged();

    private void FiltersChanged()
    {
        if (_rebuildingOptions) return;
        OnPropertyChanged(nameof(HasActiveFilters));
        ItemsView.Refresh();
        UpdateVisibleCount();
    }

    private bool _rebuildingOptions;

    /// <summary>Genres and decades come from what's loaded; a choice that still exists stays selected.</summary>
    private void RebuildFilterOptions(IReadOnlyList<PosterCardInfo> cards)
    {
        _rebuildingOptions = true;
        try
        {
            var genre = SelectedGenre?.Value;
            var decade = SelectedDecade?.Value;

            Replace(GenreOptions, LibraryFilters.AllGenres(cards).Select(g => new FilterOption<string?>(g, g)));
            Replace(DecadeOptions, LibraryFilters.AllDecades(cards).Select(d => new FilterOption<int?>(LibraryFilters.DecadeName(d), d)));

            SelectedGenre = GenreOptions.FirstOrDefault(o => string.Equals(o.Value, genre, StringComparison.OrdinalIgnoreCase)) ?? GenreOptions[0];
            SelectedDecade = DecadeOptions.FirstOrDefault(o => o.Value == decade) ?? DecadeOptions[0];
        }
        finally
        {
            _rebuildingOptions = false;
        }
        OnPropertyChanged(nameof(HasGenres));
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    private static void Replace<T>(ObservableCollection<FilterOption<T>> options, IEnumerable<FilterOption<T>> items)
    {
        var first = options[0];   // "All genres" / "Any year"
        options.Clear();
        options.Add(first);
        foreach (var item in items) options.Add(item);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _rebuildingOptions = true;
        SelectedGenre = GenreOptions[0];
        SelectedDecade = DecadeOptions[0];
        SelectedWatched = WatchedOptions[0];
        _rebuildingOptions = false;
        Filter = "";
        FiltersChanged();
    }

    // ------------------------------------------------------------------ page actions (collection pages)

    /// <summary>Entries for the page's ⋯ menu; none on Movies and TV Shows.</summary>
    public virtual IReadOnlyList<PageAction> PageActions => [];
    public bool HasPageActions => PageActions.Count > 0;

    /// <summary>Shows "Remove from this collection" in the poster menu.</summary>
    public virtual bool CanRemoveItems => false;

    [RelayCommand]
    private Task RemoveItem(PosterItemViewModel? item) => item is null ? Task.CompletedTask : RemoveItemAsync(item);

    protected virtual Task RemoveItemAsync(PosterItemViewModel item) => Task.CompletedTask;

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

    /// <summary>The empty page's button; empty hides it.</summary>
    public virtual string EmptyActionText => "Open Settings";
    protected abstract string ItemNoun { get; }

    protected abstract Task<IReadOnlyList<PosterCardInfo>> LoadAsync();
    protected abstract Task OpenAsync(PosterItemViewModel item);

    public Task OnNavigatedToAsync(object? parameter)
    {
        OnParameter(parameter);
        return LoadItemsAsync();
    }

    /// <summary>The navigation parameter, before the first load (a collection page's id).</summary>
    protected virtual void OnParameter(object? parameter) { }

    protected async Task LoadItemsAsync()
    {
        var cards = await LoadAsync();

        RebuildFilterOptions(cards);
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

    /// <summary>The search text (case and accent insensitive: "amelie" finds "Amélie"), then the drop downs.</summary>
    private bool MatchesFilter(object item)
    {
        if (item is not PosterItemViewModel p) return false;
        if (!string.IsNullOrWhiteSpace(Filter)
            && Compare.IndexOf(p.Title, Filter.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) < 0) return false;
        return LibraryFilters.Matches(p.Info, SelectedGenre?.Value, SelectedDecade?.Value, SelectedWatched?.Value ?? WatchedFilter.All);
    }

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
