using Layover.Core.Models;

namespace Layover.Core.Tests;

public class PlaybackRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
    private const long Hour = 3_600_000;

    [Fact]
    public void Progress_in_the_middle_is_saved()
    {
        var s = new PlaybackState();
        PlaybackRules.ApplyProgress(s, 20 * 60_000, Hour, Now);

        Assert.Equal((20 * 60_000L, Hour, false, 0), (s.PositionMs, s.DurationMs, s.IsWatched, s.PlayCount));
        Assert.Equal(Now, s.LastPlayedUtc);
    }

    [Fact]
    public void Under_thirty_seconds_does_not_count_as_started()
    {
        var s = new PlaybackState();
        PlaybackRules.ApplyProgress(s, 29_000, Hour, Now);

        Assert.Equal(0, s.PositionMs);
        Assert.False(s.IsWatched);
    }

    [Theory]
    [InlineData(0.90)]
    [InlineData(0.97)]
    [InlineData(1.0)]
    public void Ninety_percent_counts_as_watched_and_clears_the_resume_point(double fraction)
    {
        var s = new PlaybackState { PositionMs = 10 * 60_000 };
        PlaybackRules.ApplyProgress(s, (long)(Hour * fraction), Hour, Now);

        Assert.True(s.IsWatched);
        Assert.Equal(0, s.PositionMs);
        Assert.Equal(1, s.PlayCount);
    }

    [Fact]
    public void Play_count_goes_up_once_per_viewing()
    {
        var s = new PlaybackState();
        PlaybackRules.ApplyProgress(s, (long)(Hour * 0.92), Hour, Now);
        PlaybackRules.ApplyProgress(s, (long)(Hour * 0.95), Hour, Now);   // the timer saves again during the credits
        Assert.Equal(1, s.PlayCount);
    }

    [Fact]
    public void A_rewatch_keeps_the_watched_flag_until_past_thirty_seconds()
    {
        var s = new PlaybackState { IsWatched = true, PlayCount = 1 };

        PlaybackRules.ApplyProgress(s, 10_000, Hour, Now);
        Assert.True(s.IsWatched);

        PlaybackRules.ApplyProgress(s, 5 * 60_000, Hour, Now);
        Assert.False(s.IsWatched);
        Assert.Equal(5 * 60_000, s.PositionMs);

        PlaybackRules.ApplyProgress(s, Hour, Hour, Now);
        Assert.True(s.IsWatched);
        Assert.Equal(2, s.PlayCount);
    }

    [Fact]
    public void Unknown_duration_keeps_the_last_known_one()
    {
        var s = new PlaybackState { DurationMs = Hour };
        PlaybackRules.ApplyProgress(s, 60_000, 0, Now);

        Assert.Equal(Hour, s.DurationMs);
        Assert.Equal(60_000, s.PositionMs);
    }

    [Fact]
    public void Set_watched_by_hand_clears_the_position()
    {
        var s = new PlaybackState { PositionMs = 40 * 60_000 };

        PlaybackRules.SetWatched(s, true);
        Assert.Equal((true, 0L, 1), (s.IsWatched, s.PositionMs, s.PlayCount));

        PlaybackRules.SetWatched(s, true);   // already watched: no extra play
        Assert.Equal(1, s.PlayCount);

        PlaybackRules.SetWatched(s, false);
        Assert.Equal((false, 0L, 1), (s.IsWatched, s.PositionMs, s.PlayCount));
    }

    [Theory]
    [InlineData(600_000, false, false, 600_000)]   // resume
    [InlineData(600_000, false, true, 0)]          // start over
    [InlineData(0, true, false, 0)]                // finished: start again from the top
    [InlineData(0, false, false, 0)]               // never played
    public void Start_position(long saved, bool watched, bool fromStart, long expected)
    {
        var s = new PlaybackState { PositionMs = saved, IsWatched = watched };
        Assert.Equal(expected, PlaybackRules.StartPosition(s, fromStart));
    }
}
