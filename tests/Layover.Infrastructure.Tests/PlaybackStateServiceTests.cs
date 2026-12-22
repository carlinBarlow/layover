using Layover.Core.Models;
using Layover.Infrastructure.Playback;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Tests;

public sealed class PlaybackStateServiceTests : IAsyncLifetime
{
    private TestDatabase _db = null!;
    private PlaybackStateService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _service = new PlaybackStateService(_db);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Get_returns_an_unsaved_blank_state_for_an_unplayed_item()
    {
        var state = await _service.GetAsync(MediaKind.Movie, 7);

        Assert.Equal((MediaKind.Movie, 7, 0L, false, 0), (state.Kind, state.MediaId, state.PositionMs, state.IsWatched, state.Id));
        Assert.Equal(0, await Count());
    }

    [Fact]
    public async Task Progress_is_saved_and_updated_in_one_row()
    {
        await _service.SaveProgressAsync(MediaKind.Movie, 1, 60_000, 3_600_000);
        await _service.SaveProgressAsync(MediaKind.Movie, 1, 120_000, 3_600_000);

        var state = await _service.GetAsync(MediaKind.Movie, 1);
        Assert.Equal((120_000L, 3_600_000L), (state.PositionMs, state.DurationMs));
        Assert.NotNull(state.LastPlayedUtc);
        Assert.Equal(1, await Count());
    }

    [Fact]
    public async Task Movies_and_episodes_with_the_same_id_are_separate()
    {
        await _service.SaveProgressAsync(MediaKind.Movie, 1, 60_000, 3_600_000);
        await _service.SaveProgressAsync(MediaKind.Episode, 1, 90_000, 1_800_000);

        Assert.Equal(60_000, (await _service.GetAsync(MediaKind.Movie, 1)).PositionMs);
        Assert.Equal(90_000, (await _service.GetAsync(MediaKind.Episode, 1)).PositionMs);
    }

    [Fact]
    public async Task Reaching_ninety_percent_marks_watched()
    {
        await _service.SaveProgressAsync(MediaKind.Episode, 3, 1_700_000, 1_800_000);

        var state = await _service.GetAsync(MediaKind.Episode, 3);
        Assert.Equal((true, 0L, 1), (state.IsWatched, state.PositionMs, state.PlayCount));
    }

    [Fact]
    public async Task Set_watched_creates_or_updates_the_row()
    {
        await _service.SetWatchedAsync(MediaKind.Movie, 5, true);
        Assert.True((await _service.GetAsync(MediaKind.Movie, 5)).IsWatched);

        await _service.SetWatchedAsync(MediaKind.Movie, 5, false);
        Assert.False((await _service.GetAsync(MediaKind.Movie, 5)).IsWatched);
    }

    [Fact]
    public async Task A_whole_season_is_marked_watched_in_one_go()
    {
        await _service.SaveProgressAsync(MediaKind.Episode, 2, 600_000, 1_800_000);   // E2 was half watched

        await _service.SetWatchedAsync(MediaKind.Episode, [1, 2, 3], true);

        foreach (var id in new[] { 1, 2, 3 })
        {
            var s = await _service.GetAsync(MediaKind.Episode, id);
            Assert.Equal((true, 0L), (s.IsWatched, s.PositionMs));
        }
        Assert.Equal(3, await Count());
    }

    [Fact]
    public async Task Marking_a_season_unwatched_adds_no_rows_for_unplayed_episodes()
    {
        await _service.SetWatchedAsync(MediaKind.Episode, 1, true);

        await _service.SetWatchedAsync(MediaKind.Episode, [1, 2, 3], false);

        Assert.False((await _service.GetAsync(MediaKind.Episode, 1)).IsWatched);
        Assert.Equal(1, await Count());
    }

    [Fact]
    public async Task Track_choices_are_kept_alongside_progress()
    {
        await _service.SaveProgressAsync(MediaKind.Movie, 2, 600_000, 3_600_000);
        await _service.SaveTrackPrefsAsync(MediaKind.Movie, 2, audioTrackId: 3, subtitleTrackId: -1,
                                           externalSubtitlePath: @"D:\subs\film.srt", subtitleDelayMs: 300);

        var state = await _service.GetAsync(MediaKind.Movie, 2);
        Assert.Equal((3, -1, @"D:\subs\film.srt", 300L), (state.AudioTrackId, state.SubtitleTrackId, state.ExternalSubtitlePath, state.SubtitleDelayMs));
        Assert.Equal(600_000, state.PositionMs);
    }

    [Fact]
    public async Task Saves_that_overlap_do_not_collide_on_the_first_row()
    {
        // The timer, a pause and closing can all save at once; each would insert the item's first row
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            _service.SaveProgressAsync(MediaKind.Movie, 9, 60_000 + i, 3_600_000)));

        Assert.Equal(1, await Count());
    }

    [Fact]
    public async Task Series_intro_times_are_set_and_cleared()
    {
        int seriesId;
        await using (var db = _db.CreateDbContext())
        {
            var folder = new LibraryFolder { Path = @"C:\TV", Kind = LibraryKind.TvShows };
            var series = new Series { FolderPath = @"C:\TV\Show", Title = "Show", LibraryFolder = folder };
            db.Series.Add(series);
            await db.SaveChangesAsync();
            seriesId = series.Id;
        }

        await _service.SetSeriesIntroAsync(seriesId, 45_000, 90_000);
        Assert.Equal((45_000L, 90_000L), await IntroOf(seriesId));

        await _service.SetSeriesIntroAsync(seriesId, 30_000, null);   // a start alone means nothing
        Assert.Equal((null, null), await IntroOf(seriesId));
    }

    private async Task<(long?, long?)> IntroOf(int seriesId)
    {
        await using var db = _db.CreateDbContext();
        var s = await db.Series.SingleAsync(x => x.Id == seriesId);
        return (s.IntroStartMs, s.IntroEndMs);
    }

    private async Task<int> Count()
    {
        await using var db = _db.CreateDbContext();
        return await db.PlaybackStates.CountAsync();
    }
}
