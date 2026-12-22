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

/// <summary>The show page: header like the movie page, season chips, and the selected season's episodes.</summary>
public partial class SeriesDetailViewModel(ILibraryReader reader, IMetadataService metadata, IDialogService dialogs,
                                           IPlaybackLauncher player, ILogger<SeriesDetailViewModel> log)
    : DetailPageViewModel(metadata, dialogs, log)
{
    /// <summary>Plays the episode, resuming where it was left off.</summary>
    [RelayCommand]
    private Task PlayEpisode(EpisodeItemViewModel? episode) =>
        episode is null ? Task.CompletedTask : player.PlayAsync(MediaKind.Episode, episode.Info.Id);

    [ObservableProperty]
    private SeriesDetailInfo? _series;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Episodes))]
    private SeasonInfo? _selectedSeason;

    protected override LibraryKind Kind => LibraryKind.TvShows;
    protected override (string Title, int? Year) SearchHint => (Series?.Title ?? "", Series?.Year);
    protected override string? LocationPath => Series?.FolderPath;

    public IReadOnlyList<SeasonInfo> Seasons => Series?.Seasons ?? [];
    public bool HasSeveralSeasons => Seasons.Count > 1;
    public IReadOnlyList<EpisodeItemViewModel> Episodes =>
        SelectedSeason?.Episodes.Select(e => new EpisodeItemViewModel(e)).ToList() ?? [];

    public string Title => Series?.Title ?? "";

    /// <summary>"2008 · TV-MA · ★ 8.9 · 2 seasons"</summary>
    public string MetaLine => Series is null ? "" : DisplayText.JoinParts(
        Series.Year?.ToString(), Series.ContentRating, DisplayText.Rating(Series.Rating),
        Series.Seasons.Count(s => s.SeasonNumber > 0) is var n and > 0 ? ShellViewModel.Count(n, "season") : null,
        ShellViewModel.Count(Series.Seasons.Sum(s => s.Episodes.Count), "episode"));

    public string? Genres => Series?.Genres;
    public string? Overview => Series?.Overview;
    public string? PosterPath => Series?.PosterPath;
    public string? BackdropPath => Series?.BackdropPath;
    public string? StatusNote => Series is null ? null : StatusNoteFor(Series.Status);
    public string? AvailabilityNote => Series is { IsUnavailable: true } ? "The drive with this show isn't connected." : null;

    partial void OnSeriesChanged(SeriesDetailInfo? value) => OnPropertyChanged(string.Empty);

    protected override async Task ReloadAsync()
    {
        // Keep the same season selected across a reload (after Fix match, say)
        var keepSeason = SelectedSeason?.SeasonNumber;
        Series = await reader.GetSeriesAsync(ItemId);
        IsGone = Series is null;
        SelectedSeason = Seasons.FirstOrDefault(s => s.SeasonNumber == keepSeason) ?? Seasons.FirstOrDefault();
    }
}
