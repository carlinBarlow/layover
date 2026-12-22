using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;

namespace Layover.App.ViewModels.Items;

/// <summary>
/// A portrait poster card. Plain immutable objects, not ObservableObjects: a grid can hold thousands of them,
/// and when watch progress changes the page simply reloads.
/// </summary>
public sealed class PosterItemViewModel(PosterCardInfo info)
{
    public PosterCardInfo Info { get; } = info;

    public LibraryItemKind Kind => Info.Kind;
    public int Id => Info.Id;
    public string Title => Info.Title;
    public string? PosterPath => Info.PosterPath;
    public bool IsUnavailable => Info.IsUnavailable;
    public bool IsWatched => Info.IsWatched;
    public double Progress => Info.Progress;

    /// <summary>Movies can go in the Flight Queue; shows go episode by episode, from the show page.</summary>
    public bool IsMovie => Kind == LibraryItemKind.Movie;

    /// <summary>Shown on the placeholder when there is no poster: film strip for movies, TV for shows.</summary>
    public string PlaceholderGlyph => Kind == LibraryItemKind.Movie ? "\uE8B2" : "\uE7F4";

    /// <summary>"2010" for a movie, "2008 · 7 episodes" for a show.</summary>
    public string Subtitle => Kind == LibraryItemKind.Series
        ? DisplayText.JoinParts(Info.Year?.ToString(), ShellViewModel.Count(Info.EpisodeCount, "episode"))
        : Info.Year?.ToString() ?? "";
}

/// <summary>A 16:9 card for Continue Watching and Recently Added Episodes.</summary>
public sealed class WideItemViewModel(WideCardInfo info)
{
    public WideCardInfo Info { get; } = info;

    public string Title => Info.Title;
    public string Subtitle => Info.Subtitle;
    public string? ImagePath => Info.ImagePath;
    public double Progress => Info.Progress;
    public bool IsUnavailable => Info.IsUnavailable;
    public string PlaceholderGlyph => Info.Kind == LibraryItemKind.Movie ? "\uE8B2" : "\uE7F4";

    public MediaKind MediaKind => Info.Kind == LibraryItemKind.Movie ? MediaKind.Movie : MediaKind.Episode;

    /// <summary>Menu wording: "Resume" for a started item, otherwise "Play".</summary>
    public string PlayLabel => Info.Progress > 0 ? "Resume" : "Play";

    public string DetailsLabel => Info.Kind == LibraryItemKind.Movie ? "Go to movie" : "Go to show";
}
