using System.Globalization;
using Layover.Core;
using Layover.Core.Services;

namespace Layover.App.ViewModels.Items;

/// <summary>One row in a show's episode list.</summary>
public sealed class EpisodeItemViewModel(EpisodeInfo info)
{
    public EpisodeInfo Info { get; } = info;

    /// <summary>
    /// "3. Pilot", "2-3. Cat's in the Bag... / ...And the Bag's in the River" for a double episode file,
    /// or "Episode 3" / "Episodes 2-3" before TMDB details arrive.
    /// </summary>
    public string Heading
    {
        get
        {
            var isDouble = Info.EpisodeNumberEnd is { } end && end > Info.EpisodeNumber;
            var numbers = isDouble ? $"{Info.EpisodeNumber}-{Info.EpisodeNumberEnd}" : $"{Info.EpisodeNumber}";
            return Info.Title is { } title ? $"{numbers}. {title}"
                 : isDouble ? $"Episodes {numbers}"
                 : $"Episode {numbers}";
        }
    }

    /// <summary>"58m · 20 Jan 2008"</summary>
    public string MetaLine => DisplayText.JoinParts(
        DisplayText.Runtime(Info.RuntimeMinutes),
        Info.AirDate?.ToString("d MMM yyyy", CultureInfo.CurrentCulture));

    /// <summary>What screen readers (and UI tests) call the row: "Play Episode 1", "Resume 3. Pilot".</summary>
    public string PlayName => (Info.Progress > 0 && !Info.IsWatched ? "Resume " : "Play ") + Heading;

    public string? Overview => Info.Overview;
    public string? StillPath => Info.StillPath;
    public bool IsWatched => Info.IsWatched;

    /// <summary>Tooltip and screen reader name for the row's check button.</summary>
    public string WatchedToggleText => (IsWatched ? "Mark as unwatched: " : "Mark as watched: ") + Heading;
    public double Progress => Info.Progress;
}
