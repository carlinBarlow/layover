using CommunityToolkit.Mvvm.ComponentModel;
using Layover.Core.Downloads;
using Layover.Core.Services;

namespace Layover.App.ViewModels.Items;

/// <summary>A Browse poster card. The poster arrives after the card is shown, and the badge follows the queue.</summary>
/// <param name="reason">Recommendations only: "Because you watched Inception", shown on hover.</param>
public sealed partial class BrowseItemViewModel(BrowseItem info, string? reason = null) : ObservableObject
{
    public BrowseItem Info { get; } = info;

    public string? Reason { get; } = string.IsNullOrEmpty(reason) ? null : reason;

    public string Title => Info.Title;
    public string Subtitle => string.Join(" · ", new[] { Info.Year?.ToString(), Info.Kind == BrowseKind.Movie ? "Movie" : "Show" }
        .Where(p => p is not null));
    public string PlaceholderGlyph => Info.Kind == BrowseKind.Movie ? "\uE8B2" : "\uE7F4";

    [ObservableProperty]
    private string? _posterPath;

    /// <summary>"In library", "Downloading 42%", or null for no badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    private string? _badge;

    /// <summary>The badge is the green "In library" one rather than a download state.</summary>
    [ObservableProperty]
    private bool _isInLibrary;

    public bool HasBadge => Badge is not null;
}

/// <summary>One line in the Downloads list on Browse.</summary>
public sealed class QueueItemViewModel(QueueItem item)
{
    public QueueItem Item { get; } = item;

    public string Title => Item.Episode is null ? Item.Title : $"{Item.Title} · {Item.Episode}";
    public double Progress => Item.Progress;
    public bool HasProblem => Item.HasProblem;
    public string? Problem => Item.Problem;

    /// <summary>"Downloading · 42% · 12 min left".</summary>
    public string StatusLine => string.Join(" · ", new[]
    {
        Item.Status,
        Item.Status == "Downloading" ? $"{ArrRules.Percent(Item.Progress)}%" : null,
        Item.Status == "Downloading" ? ArrRules.TimeLeftText(Item.TimeLeft) : null,
    }.Where(p => p is not null));
}

/// <summary>A season tick box: "Choose seasons" on Browse, and the more seasons panels.</summary>
public sealed partial class SeasonOptionViewModel(int number, string label) : ObservableObject
{
    public SeasonOptionViewModel(BrowseSeason season)
        : this(season.Number, season.EpisodeCount > 0
            ? $"{season.Name} ({season.EpisodeCount} episode{(season.EpisodeCount == 1 ? "" : "s")})"
            : season.Name)
    {
    }

    public int Number { get; } = number;
    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isChecked;
}

/// <summary>An entry in the season choice drop down.</summary>
public sealed record SeasonChoiceOption(SeasonChoice Choice, string Name)
{
    public override string ToString() => Name;
}
