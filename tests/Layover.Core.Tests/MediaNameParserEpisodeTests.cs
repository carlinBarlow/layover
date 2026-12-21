using Layover.Core.Parsing;

namespace Layover.Core.Tests;

public class MediaNameParserEpisodeTests
{
    [Theory]
    [InlineData("Show S01E05.mkv", 1, 5, null)]
    [InlineData("show.s1e5.720p.mkv", 1, 5, null)]
    [InlineData("Breaking Bad S02E13.mkv", 2, 13, null)]
    [InlineData("Show.S01.E05.mkv", 1, 5, null)]
    [InlineData("Show S01E01-E02.mkv", 1, 1, 2)]
    [InlineData("Show S01E01E02.mkv", 1, 1, 2)]
    [InlineData("Show S01E01-02.mkv", 1, 1, null)]       // bare "-02" is not treated as a range
    [InlineData("Show S10E100.mkv", 10, 100, null)]
    [InlineData("Planet Earth S00E01.mkv", 0, 1, null)]  // specials
    [InlineData("Show S01E05 Episode Title.mkv", 1, 5, null)]
    [InlineData("Show 2x07.mkv", 2, 7, null)]
    [InlineData("Show 2X07.mkv", 2, 7, null)]
    [InlineData("Test Show S01E01.mkv", 1, 1, null)]      // files in the test library
    [InlineData("Test Show S01E02-E03.mov", 1, 2, 3)]
    public void Parses_season_and_episode(string fileName, int season, int episode, int? end)
    {
        var info = MediaNameParser.ParseEpisode(fileName);
        Assert.NotNull(info);
        Assert.Equal(season, info.Season);
        Assert.Equal(episode, info.Episode);
        Assert.Equal(end, info.EpisodeEnd);
    }

    [Theory]
    [InlineData("Show 1080p.mkv")]       // must not read 1080 as an episode
    [InlineData("Show 1920x1080.mkv")]   // resolution, not 1x08
    [InlineData("Some Movie (2010).mkv")]
    [InlineData("Show - 01.mkv")]        // absolute numbering is not supported yet
    public void Returns_null_without_episode_number(string fileName)
    {
        Assert.Null(MediaNameParser.ParseEpisode(fileName));
    }

    [Theory]
    [InlineData("Season 01", 1)]
    [InlineData("Season 1", 1)]
    [InlineData("season 12", 12)]
    [InlineData("Season.02", 2)]
    [InlineData("Season01", 1)]
    [InlineData("S01", 1)]
    [InlineData("Specials", 0)]
    [InlineData("specials", 0)]
    [InlineData("Season 0", 0)]
    public void Parses_season_folder(string folder, int expected)
    {
        Assert.Equal(expected, MediaNameParser.ParseSeasonFolder(folder));
    }

    [Theory]
    [InlineData("Extras")]
    [InlineData("Season")]
    [InlineData("Season 2024")]
    [InlineData("Breaking Bad (2008)")]
    public void Non_season_folder_gives_null(string folder)
    {
        Assert.Null(MediaNameParser.ParseSeasonFolder(folder));
    }
}
