using System.IO;   // WPF projects leave System.IO out of implicit usings
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.App.Services;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>The movie page: backdrop, poster, details and actions.</summary>
public partial class MovieDetailViewModel(ILibraryReader reader, IMetadataService metadata, IDialogService dialogs,
                                          ILogger<MovieDetailViewModel> log)
    : DetailPageViewModel(metadata, dialogs, log)
{
    /// <summary>Null until loaded. Every display property below derives from it.</summary>
    [ObservableProperty]
    private MovieDetailInfo? _movie;

    protected override LibraryKind Kind => LibraryKind.Movies;
    protected override (string Title, int? Year) SearchHint => (Movie?.Title ?? "", Movie?.Year);
    protected override string? LocationPath => Movie?.FilePath;

    public string Title => Movie?.Title ?? "";
    public string? OriginalTitle => Movie?.OriginalTitle;

    /// <summary>"2010 · PG · 14m · ★ 7.3"</summary>
    public string MetaLine => Movie is null ? "" : DisplayText.JoinParts(
        Movie.Year?.ToString(), Movie.ContentRating, DisplayText.Runtime(Movie.RuntimeMinutes), DisplayText.Rating(Movie.Rating));

    public string? Genres => Movie?.Genres;
    public string? Tagline => Movie?.Tagline;
    public string? Overview => Movie?.Overview;
    public string? PosterPath => Movie?.PosterPath;
    public string? BackdropPath => Movie?.BackdropPath;
    public string? StatusNote => Movie is null ? null : StatusNoteFor(Movie.Status);
    public bool IsWatched => Movie?.IsWatched ?? false;
    public double Progress => Movie?.Progress ?? 0;

    /// <summary>"Play", or "Resume 1:12:34" when a position is saved.</summary>
    public string PlayText => Movie is { PositionMs: > 0, IsWatched: false } m ? $"Resume {DisplayText.Clock(m.PositionMs)}" : "Play";

    /// <summary>"Sintel (2010).mkv · 1.4 GB"</summary>
    public string FileLine => Movie is null ? "" : DisplayText.JoinParts(Path.GetFileName(Movie.FilePath), DisplayText.FileSize(Movie.FileSize));

    /// <summary>A warning when the file can't be played right now.</summary>
    public string? AvailabilityNote => Movie switch
    {
        { IsUnavailable: true } => "The drive with this movie isn't connected.",
        { IsMissing: true } => "This file wasn't found at the last scan. It may have been moved or deleted.",
        _ => null,
    };

    partial void OnMovieChanged(MovieDetailInfo? value) => OnPropertyChanged(string.Empty);   // refresh every derived property

    protected override async Task ReloadAsync()
    {
        Movie = await reader.GetMovieAsync(ItemId);
        IsGone = Movie is null;
    }

    /// <summary>Playback arrives with the player (Phase 9); the button is shown but disabled until then.</summary>
    [RelayCommand(CanExecute = nameof(CanPlay))]
    private void Play() { }

    private static bool CanPlay() => false;
}
