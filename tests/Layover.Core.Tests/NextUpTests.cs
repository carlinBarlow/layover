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

    // ---------------------------------------------------------------- After (auto play)

    private static string? CodeOf(EpisodeInfo? e) => e is null ? null : DisplayText.EpisodeCode(e.SeasonNumber, e.EpisodeNumber);

    private static int IdOf(IEnumerable<SeasonInfo> seasons, int season, int episode) =>
        seasons.Single(s => s.SeasonNumber == season).Episodes.Single(e => e.EpisodeNumber == episode).Id;

    [Fact]
    public void After_is_the_next_episode_in_order_whatever_is_watched()
    {
        SeasonInfo[] show = [Season(1, ".w.w")];
        Assert.Equal("S01E02", CodeOf(NextUp.After(show, IdOf(show, 1, 1))));
        Assert.Equal("S01E04", CodeOf(NextUp.After(show, IdOf(show, 1, 3))));
    }

    [Fact]
    public void After_the_last_episode_of_a_season_comes_the_next_season()
    {
        // Listed in the reader's order (specials last); the order comes from the numbers
        SeasonInfo[] show = [Season(2, ".."), Season(1, ".."), Season(0, ".")];
        Assert.Equal("S02E01", CodeOf(NextUp.After(show, IdOf(show, 1, 2))));
    }

    [Fact]
    public void After_the_last_episode_there_is_nothing_and_specials_stay_among_specials()
    {
        SeasonInfo[] show = [Season(1, ".."), Season(0, "..")];
        Assert.Null(NextUp.After(show, IdOf(show, 1, 2)));
        Assert.Equal("S00E02", CodeOf(NextUp.After(show, IdOf(show, 0, 1))));
        Assert.Null(NextUp.After(show, IdOf(show, 0, 2)));
        Assert.Null(NextUp.After(show, -1));
    }

    [Fact]
    public void After_skips_a_gap_in_the_numbering()
    {
        var season = new SeasonInfo(1, 1, "Season 1", null,
        [
            new EpisodeInfo(901, 1, 1, null, null, null, null, null, null, "a.mkv", false, 0),
            new EpisodeInfo(903, 1, 3, null, null, null, null, null, null, "c.mkv", false, 0),   // E02 not on disk
        ]);
        Assert.Equal(903, NextUp.After([season], 901)?.Id);
    }
}
