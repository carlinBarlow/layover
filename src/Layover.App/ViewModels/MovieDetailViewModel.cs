using System.IO;   // WPF projects leave System.IO out of implicit usings
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.App.Playback;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>The movie page: backdrop, poster, details and actions.</summary>
public partial class MovieDetailViewModel(ILibraryReader reader, IMetadataService metadata, IDialogService dialogs,
                                          IPlaybackLauncher player, IMediaInfoService mediaInfo, IPlaybackStateService playback,
                                          LibraryActions actions, IExtrasService extras, IDownloadCheckStore checks,
                                          IDownloadService downloads, ILibraryScanner scanner, ILogger<MovieDetailViewModel> log)
    : DetailPageViewModel(metadata, dialogs, extras, player, log)
{
    /// <summary>"This movie arrived without English subtitles", from the check after a download.</summary>
    public DownloadChecksViewModel DownloadChecks { get; } = new(checks, downloads, dialogs, scanner, log);

    [RelayCommand]
    private Task AddToFlightQueue() =>
        Movie is { } m ? actions.AddToFlightQueueAsync(LibraryItemKind.Movie, [m.Id]) : Task.CompletedTask;

    [RelayCommand]
    private Task EditCollections() =>
        Movie is { } m ? actions.EditCollectionsAsync(LibraryItemKind.Movie, m.Id, m.Title) : Task.CompletedTask;

    [RelayCommand]
    private Task DeleteFromLibrary() =>
        Movie is { } m ? actions.DeleteFromLibraryAsync(LibraryItemKind.Movie, m.Id, leavePage: true) : Task.CompletedTask;

    /// <summary>Null until loaded. Every display property below derives from it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(StartOverCommand))]
    private MovieDetailInfo? _movie;

    /// <summary>"720p H.264" and "AC3 5.1", read from the file on the first visit.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileLine))]
    private MediaTechInfo? _techInfo;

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

    /// <summary>Tooltip and screen reader name for the check button.</summary>
    public string WatchedToggleText => IsWatched ? "Mark as unwatched" : "Mark as watched";
    public double Progress => Movie?.Progress ?? 0;

    /// <summary>A saved position to resume from (it is cleared once the movie counts as watched).</summary>
    public bool CanResume => Movie is { PositionMs: > 0, IsWatched: false };

    /// <summary>"Play", or "Resume 1:12:34" when a position is saved.</summary>
    public string PlayText => CanResume ? $"Resume {DisplayText.Clock(Movie!.PositionMs)}" : "Play";

    /// <summary>"Sintel (2010).mkv · 650 MB · 720p H.264 · AC3 5.1"</summary>
    public string FileLine => Movie is null ? "" : DisplayText.JoinParts(
        Path.GetFileName(Movie.FilePath), DisplayText.FileSize(Movie.FileSize), TechInfo?.Video, TechInfo?.Audio);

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
        if (Movie is null) return;
        var file = Movie.FilePath;
        await DownloadChecks.LoadAsync(c => c.App == Layover.Core.Downloads.ArrApp.Radarr && c.Covers(file));

        if (Movie.VideoInfo is not null || Movie.AudioInfo is not null)
            TechInfo = new MediaTechInfo(Movie.VideoInfo, Movie.AudioInfo);
        else if (!Movie.IsUnavailable && !Movie.IsMissing)
            await LoadTechInfoAsync();
        await LoadExtrasAsync(LibraryItemKind.Movie, available: !Movie.IsUnavailable && !Movie.IsMissing);
    }

    // First visit: read the streams from the file (about 50 ms locally) and keep them for next time
    private async Task LoadTechInfoAsync()
    {
        try { TechInfo = await mediaInfo.GetMovieTechInfoAsync(ItemId); }
        catch (Exception ex) { Log.LogDebug(ex, "Reading stream info failed"); }
    }

    private bool CanPlay() => Movie is { IsUnavailable: false, IsMissing: false };

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task Play() => Player.PlayAsync(MediaKind.Movie, ItemId);

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private Task StartOver() => Player.PlayAsync(MediaKind.Movie, ItemId, fromStart: true);

    /// <summary>Watched clears the resume point too, so the movie leaves Continue Watching.</summary>
    [RelayCommand]
    private async Task ToggleWatched()
    {
        if (Movie is null) return;
        await playback.SetWatchedAsync(MediaKind.Movie, ItemId, !Movie.IsWatched);
        NotifyLibraryChanged();
    }
}
