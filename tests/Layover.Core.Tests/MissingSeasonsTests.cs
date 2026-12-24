using Layover.Core.Downloads;
using Layover.Core.Services;

namespace Layover.Core.Tests;

public class MissingSeasonsTests
{
    private static SeasonInfo Season(int number, params int[] episodes) =>
        new(number, number, number == 0 ? "Specials" : $"Season {number}", null,
            episodes.Select(e => Episode(number, e)).ToList());

    private static EpisodeInfo Episode(int season, int number, int? end = null) =>
        new(season * 100 + number, season, number, end, null, null, null, null, null, $"S{season}E{number}.mkv", false, 0);

    private static BrowseSeason Tmdb(int number, int episodes) =>
        new(number, number == 0 ? "Specials" : $"Season {number}", episodes, 2011 + number);

    [Fact]
    public void Seasons_not_in_the_library_are_missing_in_order_with_specials_last()
    {
        var library = new[] { Season(1, 1, 2, 3), Season(2, 1, 2, 3) };
        var tmdb = new[] { Tmdb(0, 4), Tmdb(1, 3), Tmdb(2, 3), Tmdb(4, 10), Tmdb(3, 10) };

        var missing = MissingSeasons.Find(library, tmdb, null);

        Assert.Equal([3, 4, 0], missing.Select(m => m.Number));
        Assert.Equal("Season 3 (10 episodes)", missing[0].Label);
        Assert.False(missing[0].IsPartial);
    }

    [Fact]
    public void A_season_with_fewer_episodes_than_tmdb_is_partial()
    {
        var missing = MissingSeasons.Find([Season(1, 1, 2, 3, 4)], [Tmdb(1, 10)], null);

        var season = Assert.Single(missing);
        Assert.True(season.IsPartial);
        Assert.Equal((4, 10), (season.Have, season.Aired));
        Assert.Equal("Season 1 (4 of 10 episodes)", season.Label);
    }

    [Fact]
    public void A_double_episode_file_counts_as_both_episodes()
    {
        var library = new[] { new SeasonInfo(1, 1, "Season 1", null, [Episode(1, 1), Episode(1, 2, end: 3)]) };
        Assert.Empty(MissingSeasons.Find(library, [Tmdb(1, 3)], null));
        Assert.Equal(3, MissingSeasons.EpisodeCount(library[0].Episodes));
    }

    [Fact]
    public void A_season_still_airing_only_counts_episodes_that_have_aired()
    {
        // TMDB lists 10 episodes of season 2, but only 4 are out; the library has all 4
        var library = new[] { Season(1, 1, 2), Season(2, 1, 2, 3, 4) };
        var tmdb = new[] { Tmdb(1, 2), Tmdb(2, 10) };

        Assert.Empty(MissingSeasons.Find(library, tmdb, new EpisodeRef(2, 4)));

        var behind = MissingSeasons.Find([Season(1, 1, 2), Season(2, 1, 2)], tmdb, new EpisodeRef(2, 4));
        Assert.Equal("Season 2 (2 of 4 episodes)", Assert.Single(behind).Label);
    }

    [Fact]
    public void A_season_with_nothing_aired_yet_is_left_out()
    {
        var tmdb = new[] { Tmdb(1, 8), Tmdb(2, 8), Tmdb(3, 8) };
        var missing = MissingSeasons.Find([Season(1, 1, 2, 3, 4, 5, 6, 7, 8)], tmdb, new EpisodeRef(2, 8));
        Assert.Equal([2], missing.Select(m => m.Number));
    }

    [Fact]
    public void Specials_use_tmdbs_count_whatever_has_aired()
    {
        var missing = MissingSeasons.Find([Season(1, 1)], [Tmdb(0, 2), Tmdb(1, 1)], new EpisodeRef(1, 1));
        Assert.Equal("Specials (2 episodes)", Assert.Single(missing).Label);
    }

    [Fact]
    public void A_complete_library_is_missing_nothing()
    {
        Assert.Empty(MissingSeasons.Find([Season(1, 1, 2), Season(2, 1)], [Tmdb(1, 2), Tmdb(2, 1)], null));
    }

    [Fact]
    public void A_library_season_tmdb_does_not_list_is_ignored()
    {
        Assert.Empty(MissingSeasons.Find([Season(1, 1), Season(7, 1)], [Tmdb(1, 1)], null));
    }

    [Fact]
    public void One_episode_reads_in_the_singular()
    {
        Assert.Equal("Season 2 (1 episode)", Assert.Single(MissingSeasons.Find([], [Tmdb(2, 1)], null)).Label);
    }
}
