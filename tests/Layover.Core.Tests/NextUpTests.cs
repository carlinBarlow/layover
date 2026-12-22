using Layover.Core.Services;

namespace Layover.Core.Tests;

public class NextUpTests
{
    private static int _nextId;

    // "w" watched, "p" started (in progress), "." untouched
    private static SeasonInfo Season(int number, string states) => new(
        number, number, DisplayText.SeasonName(number), null,
        states.Select((c, i) => new EpisodeInfo(
            ++_nextId, number, i + 1, null, null, null, null, null, null, $"S{number}E{i + 1}.mkv",
            IsWatched: c == 'w', Progress: c == 'p' ? 0.4 : 0)).ToList());

    private static string? Code(NextUp.Pick? pick) =>
        pick is null ? null : DisplayText.EpisodeCode(pick.Episode.SeasonNumber, pick.Episode.EpisodeNumber);

    [Fact]
    public void A_fresh_show_starts_at_the_first_episode()
    {
        var pick = NextUp.For([Season(1, "...")]);
        Assert.Equal(("S01E01", false, false), (Code(pick), pick!.Resume, pick.Rewatch));
    }

    [Fact]
    public void After_the_furthest_watched_episode_comes_the_next_one()
    {
        Assert.Equal("S01E03", Code(NextUp.For([Season(1, "ww..")])));
        Assert.Equal("S01E04", Code(NextUp.For([Season(1, "w.w.")])));   // skipped E02 stays skipped
    }

    [Fact]
    public void An_episode_in_progress_is_resumed()
    {
        var pick = NextUp.For([Season(1, "wp..")]);
        Assert.Equal(("S01E02", true), (Code(pick), pick!.Resume));
    }

    [Fact]
    public void A_started_episode_before_the_furthest_watched_one_is_ignored()
    {
        Assert.Equal("S01E04", Code(NextUp.For([Season(1, "wpw.")])));
    }

    [Fact]
    public void The_next_season_follows_the_last_episode_of_a_season()
    {
        Assert.Equal("S02E01", Code(NextUp.For([Season(1, "www"), Season(2, "...")])));
    }

    [Fact]
    public void Specials_are_left_out_of_the_order()
    {
        // The reader lists Specials last; they must not count as "after" the regular seasons, or before them
        Assert.Equal("S01E02", Code(NextUp.For([Season(1, "w.."), Season(0, "ww")])));
        Assert.Equal("S01E01", Code(NextUp.For([Season(0, "ww"), Season(1, "...")])));
    }

    [Fact]
    public void A_show_with_only_specials_still_gets_a_pick()
    {
        Assert.Equal("S00E02", Code(NextUp.For([Season(0, "w.")])));
    }

    [Fact]
    public void Everything_watched_offers_to_start_again()
    {
        var pick = NextUp.For([Season(1, "ww"), Season(2, "ww")]);
        Assert.Equal(("S01E01", true), (Code(pick), pick!.Rewatch));
    }

    [Fact]
    public void No_episodes_no_pick()
    {
        Assert.Null(NextUp.For([]));
    }
}
