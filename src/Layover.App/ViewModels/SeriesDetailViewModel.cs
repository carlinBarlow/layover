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
                                           IPlaybackLauncher player, IPlaybackStateService playback,
                                           ILogger<SeriesDetailViewModel> log)
    : DetailPageViewModel(metadata, dialogs, log)
{
    /// <summary>Plays the episode, resuming where it was left off.</summary>
    [RelayCommand]
    private Task PlayEpisode(EpisodeItemViewModel? episode) =>
        episode is null ? Task.CompletedTask : player.PlayAsync(MediaKind.Episode, episode.Info.Id);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PlayNextCommand))]
    private SeriesDetailInfo? _series;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Episodes), nameof(IsSeasonWatched), nameof(SeasonWatchedText))]
    private SeasonInfo? _selectedSeason;

    // ------------------------------------------------------------------ next episode

    /// <summary>The episode the main button plays: one in progress, else the next unwatched one.</summary>
    public NextUp.Pick? Next => Series is null ? null : NextUp.For(Series.Seasons);

    /// <summary>"Resume S01E02", "Play S01E03", or "Watch again from S01E01" once everything is watched.</summary>
    public string NextText => Next switch
    {
        null => "Play",
        { Resume: true } n => $"Resume {Code(n.Episode)}",
        { Rewatch: true } n => $"Watch again from {Code(n.Episode)}",
        var n => $"Play {Code(n.Episode)}",
    };

    /// <summary>The episode's title under the button, when TMDB has one.</summary>
    public string? NextTitle => Next?.Episode.Title;

    private bool HasNext() => Next is not null;

    [RelayCommand(CanExecute = nameof(HasNext))]
    private Task PlayNext() => Next is { } n ? player.PlayAsync(MediaKind.Episode, n.Episode.Id) : Task.CompletedTask;

    private static string Code(EpisodeInfo e) => DisplayText.EpisodeCode(e.SeasonNumber, e.EpisodeNumber, e.EpisodeNumberEnd);

    // ------------------------------------------------------------------ watched

    [RelayCommand]
    private async Task ToggleEpisodeWatched(EpisodeItemViewModel? episode)
    {
        if (episode is null) return;
        await playback.SetWatchedAsync(MediaKind.Episode, episode.Info.Id, !episode.IsWatched);
        NotifyLibraryChanged();
    }

    public bool IsSeasonWatched => SelectedSeason is { Episodes.Count: > 0 } s && s.Episodes.All(e => e.IsWatched);

    /// <summary>"Mark Season 1 as watched", or "as unwatched" once every episode in it is.</summary>
    public string SeasonWatchedText => SelectedSeason is { } s
        ? $"Mark {s.Name} as {(IsSeasonWatched ? "unwatched" : "watched")}"
        : "Mark season as watched";

    [RelayCommand]
    private async Task ToggleSeasonWatched()
    {
        if (SelectedSeason is not { } season) return;
        await playback.SetWatchedAsync(MediaKind.Episode, season.Episodes.Select(e => e.Id).ToList(), !IsSeasonWatched);
        NotifyLibraryChanged();
    }

    // ------------------------------------------------------------------ skip intro

    /// <summary>"Skip Intro: 0:45 to 1:30…" once set, so the menu shows the current times.</summary>
    public string IntroMenuText => Series is { IntroEndMs: { } end } s
        ? $"Skip Intro: {DisplayText.Clock(s.IntroStartMs ?? 0)} to {DisplayText.Clock(end)}…"
        : "Set Skip Intro times…";

    [RelayCommand]
    private async Task SetIntro()
    {
        if (Series is not { } s) return;
        if (Dialogs.ShowIntroTimes(s.Title, s.IntroStartMs, s.IntroEndMs) is not { } times) return;
        await playback.SetSeriesIntroAsync(s.Id, times.StartMs, times.EndMs);
        await ReloadAsync();
    }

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
