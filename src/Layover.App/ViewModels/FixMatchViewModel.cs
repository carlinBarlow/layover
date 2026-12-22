using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>The Fix match dialog: search TMDB by hand and pick the right movie or show.</summary>
public partial class FixMatchViewModel(IMetadataService metadata, ILogger<FixMatchViewModel> log) : ObservableObject
{
    private LibraryKind _kind;
    private int _itemId;

    /// <summary>Raised after a match was applied; the dialog closes with success.</summary>
    public event EventHandler? Applied;

    [ObservableProperty]
    private string _query = "";

    [ObservableProperty]
    private string _yearText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private MatchCandidate? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(SearchCommand))]
    private bool _isWorking;

    /// <summary>"Searching…", "No results…" or an error; null hides it.</summary>
    [ObservableProperty]
    private string? _status;

    public ObservableCollection<MatchCandidate> Results { get; } = [];

    public string Heading { get; private set; } = "";
    public string Explanation { get; private set; } = "";

    public void Init(LibraryKind kind, int itemId, string title, int? year)
    {
        (_kind, _itemId) = (kind, itemId);
        Query = title;
        YearText = year?.ToString(CultureInfo.InvariantCulture) ?? "";
        var noun = kind == LibraryKind.Movies ? "movie" : "show";
        Heading = "Fix match";
        Explanation = $"Search TMDB and pick the right {noun}. Its details and artwork replace the current ones, and Layover won't change it again on its own.";
    }

    private bool CanSearch() => !IsWorking;

    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task Search()
    {
        if (string.IsNullOrWhiteSpace(Query)) return;
        var year = int.TryParse(YearText, NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : (int?)null;

        IsWorking = true;
        Status = "Searching…";
        Results.Clear();
        try
        {
            foreach (var result in await metadata.SearchAsync(_kind, Query, year)) Results.Add(result);
            Status = Results.Count > 0 ? null
                   : year is not null ? "No results. Try clearing the year, or a shorter title."
                   : "No results. Try a shorter title or a different spelling.";
            Selected = Results.FirstOrDefault();
        }
        catch (Exception ex)
        {
            log.LogInformation("Fix match search failed: {Reason}", ex.Message);
            Status = "Couldn't reach TMDB. Check your connection and try again.";
        }
        finally
        {
            IsWorking = false;
        }
    }

    private bool CanApply() => Selected is not null && !IsWorking;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task Apply()
    {
        if (Selected is null) return;
        IsWorking = true;
        Status = "Fetching details and artwork…";
        try
        {
            await metadata.ApplyMatchAsync(_kind, _itemId, Selected.TmdbId);
            Applied?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Applying a match failed");
            Status = "That didn't work. Check your connection and try again.";
        }
        finally
        {
            IsWorking = false;
        }
    }
}
