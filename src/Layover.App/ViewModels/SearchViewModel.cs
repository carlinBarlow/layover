using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.Core;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>One search hit. The first hit of each kind carries the group heading ("Movies", "Episodes").</summary>
public sealed class SearchResultViewModel(SearchEntry entry, string? groupHeading)
{
    public SearchEntry Entry { get; } = entry;
    public string Title => Entry.Title;
    public string? Context => Entry.Context;
    public string? ImagePath => Entry.ImagePath;
    public string? GroupHeading { get; } = groupHeading;
    public bool HasGroupHeading => GroupHeading is not null;
    public bool IsEpisode => Entry.Kind == LibraryItemKind.Episode;
    public string PlaceholderGlyph => Entry.Kind == LibraryItemKind.Movie ? "\uE8B2" : "\uE7F4";
}

/// <summary>
/// The Ctrl+K search panel over every page: movies, shows and episodes, matched as you type. The library's
/// titles load once when the panel first opens and again only after the library changes.
/// </summary>
public sealed partial class SearchViewModel : ObservableObject
{
    private readonly ILibraryReader _reader;
    private readonly INavigationService _navigation;
    private readonly ILogger<SearchViewModel> _log;
    private IReadOnlyList<SearchEntry>? _entries;

    public SearchViewModel(ILibraryReader reader, INavigationService navigation, ILogger<SearchViewModel> log)
    {
        _reader = reader;
        _navigation = navigation;
        _log = log;
        WeakReferenceMessenger.Default.Register<SearchViewModel, LibraryChangedMessage>(this, static (vm, msg) =>
        {
            vm._entries = null;
            if (vm.IsOpen) _ = vm.RefreshAsync();
        });
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _query = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResults), nameof(ShowNoResults))]
    private IReadOnlyList<SearchResultViewModel> _results = [];

    [ObservableProperty]
    private SearchResultViewModel? _selected;

    public bool HasResults => Results.Count > 0;

    /// <summary>"Nothing matches" once something is typed and the titles have loaded.</summary>
    public bool ShowNoResults => Results.Count == 0 && !string.IsNullOrWhiteSpace(Query) && _entries is not null;

    partial void OnQueryChanged(string value) => Update();

    [RelayCommand]
    private async Task Open()
    {
        if (IsOpen) return;
        Query = "";
        IsOpen = true;
        if (_entries is null) await RefreshAsync();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private async Task RefreshAsync()
    {
        try
        {
            _entries = await _reader.GetSearchEntriesAsync();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Loading titles for search failed");
            _entries = [];
        }
        Update();
    }

    private void Update()
    {
        var hits = LibrarySearch.Find(_entries ?? [], Query);
        var rows = new List<SearchResultViewModel>(hits.Count);
        LibraryItemKind? lastKind = null;
        foreach (var hit in hits)
        {
            var kind = hit.Entry.Kind;
            rows.Add(new SearchResultViewModel(hit.Entry, kind == lastKind ? null : GroupName(kind)));
            lastKind = kind;
        }
        Results = rows;
        Selected = rows.FirstOrDefault();
        OnPropertyChanged(nameof(ShowNoResults));
    }

    private static string GroupName(LibraryItemKind kind) => kind switch
    {
        LibraryItemKind.Movie => "Movies",
        LibraryItemKind.Series => "TV Shows",
        _ => "Episodes",
    };

    /// <summary>Up and Down in the box move the highlight, wrapping at the ends.</summary>
    public void MoveSelection(int step)
    {
        if (Results.Count == 0) return;
        var index = Selected is null ? -1 : IndexOf(Selected);
        Selected = Results[((index + step) % Results.Count + Results.Count) % Results.Count];
    }

    private int IndexOf(SearchResultViewModel row)
    {
        for (var i = 0; i < Results.Count; i++)
            if (ReferenceEquals(Results[i], row)) return i;
        return -1;
    }

    /// <summary>Opens a result: a movie's page, a show's page, or an episode's show at its season.</summary>
    [RelayCommand]
    private async Task Choose(SearchResultViewModel? row)
    {
        row ??= Selected;
        if (row is null) return;
        IsOpen = false;
        var e = row.Entry;
        switch (e.Kind)
        {
            case LibraryItemKind.Movie:
                await _navigation.NavigateToAsync<MovieDetailViewModel>(e.Id);
                break;
            case LibraryItemKind.Series:
                await _navigation.NavigateToAsync<SeriesDetailViewModel>(e.Id);
                break;
            case LibraryItemKind.Episode when e.SeriesId is { } seriesId:
                await _navigation.NavigateToAsync<SeriesDetailViewModel>(new SeriesPageRequest(seriesId, e.SeasonNumber));
                break;
        }
    }
}
