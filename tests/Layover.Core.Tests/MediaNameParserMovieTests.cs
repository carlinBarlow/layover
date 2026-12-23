using Layover.Core.Parsing;

namespace Layover.Core.Tests;

public class MediaNameParserMovieTests
{
    [Theory]
    // Convention folder names
    [InlineData("Inception (2010)", "Inception", 2010)]
    [InlineData("2001 A Space Odyssey (1968)", "2001 A Space Odyssey", 1968)]
    [InlineData("1917 (2019)", "1917", 2019)]
    [InlineData("2012 (2009)", "2012", 2009)]
    [InlineData("Big Buck Bunny (2008)", "Big Buck Bunny", 2008)]
    [InlineData("Sintel (2010)", "Sintel", 2010)]
    [InlineData("Test Show (2020)", "Test Show", 2020)]
    // Punctuation in convention names is kept
    [InlineData("Mr. Robot (2015)", "Mr. Robot", 2015)]
    [InlineData("S.W.A.T. (2017)", "S.W.A.T.", 2017)]
    [InlineData("Dr. Strangelove (1964)", "Dr. Strangelove", 1964)]
    [InlineData("Spider-Man Across the Spider-Verse (2023)", "Spider-Man Across the Spider-Verse", 2023)]
    [InlineData("Movie (Director's Cut) (2010)", "Movie (Director's Cut)", 2010)]
    // Messy scene style names
    [InlineData("Blade.Runner.2049.2017.1080p.BluRay.x264", "Blade Runner 2049", 2017)]
    [InlineData("Tears.of.Steel.2012.1080p.WEB.x264", "Tears of Steel", 2012)]
    [InlineData("Tears.of.Steel.2012.720p.WEB.x264", "Tears of Steel", 2012)]   // file in the test library
    [InlineData("Heat.1995.1080p.BluRay.x264", "Heat", 1995)]
    [InlineData("Dune.Part.Two.2024.2160p.UHD.BluRay.x265", "Dune Part Two", 2024)]
    [InlineData("The_Thing_1982_720p", "The Thing", 1982)]
    [InlineData("2012.2009.1080p", "2012", 2009)]
    // Loose names with spaces
    [InlineData("Heat 1995", "Heat", 1995)]
    [InlineData("Movie [2010]", "Movie", 2010)]
    [InlineData("Movie - 2010", "Movie", 2010)]
    [InlineData("Mr. Robot 2015 1080p", "Mr. Robot", 2015)]
    public void Parses_title_and_year(string name, string title, int year)
    {
        var info = MediaNameParser.ParseMovie(name);
        Assert.Equal(title, info.Title);
        Assert.Equal(year, info.Year);
        Assert.Null(info.TmdbId);
    }

    [Theory]
    [InlineData("Amelie", "Amelie")]
    [InlineData("1917", "1917")]                       // a number at the start is a title, not a year
    [InlineData("Some.Movie.1080p.BluRay", "Some Movie")]
    [InlineData("  Spaced Out  ", "Spaced Out")]
    public void Name_without_year_gives_title_only(string name, string title)
    {
        var info = MediaNameParser.ParseMovie(name);
        Assert.Equal(title, info.Title);
        Assert.Null(info.Year);
    }

    [Theory]
    [InlineData("The Matrix (1999) [tmdbid-603]", "The Matrix", 1999, 603)]
    [InlineData("[tmdbid-1044] Planet Earth (2006)", "Planet Earth", 2006, 1044)]
    [InlineData("Planet Earth (2006) [TMDBID-1044]", "Planet Earth", 2006, 1044)]
    [InlineData("Inception (2010) {tmdb-27205}", "Inception", 2010, 27205)]            // Radarr's {tmdb-} style
    [InlineData("Inception (2010) [tmdb-27205]", "Inception", 2010, 27205)]
    [InlineData("Inception (2010) {tmdbid-27205}", "Inception", 2010, 27205)]
    [InlineData("Inception (2010) {imdb-tt1375666} {tmdb-27205}", "Inception", 2010, 27205)]
    [InlineData("Breaking Bad (2008) [tvdbid-81189] [tmdbid-1396]", "Breaking Bad", 2008, 1396)]
    public void Reads_tmdbid_tag(string name, string title, int year, int tmdbId)
    {
        var info = MediaNameParser.ParseMovie(name);
        Assert.Equal(title, info.Title);
        Assert.Equal(year, info.Year);
        Assert.Equal(tmdbId, info.TmdbId);
    }

    [Theory]
    [InlineData("Breaking Bad (2008) {tvdb-81189}", "Breaking Bad", 2008)]
    [InlineData("Inception (2010) [imdbid-tt1375666]", "Inception", 2010)]
    [InlineData("{imdb-tt1375666} Inception (2010)", "Inception", 2010)]
    public void Other_id_tags_are_ignored(string name, string title, int year)
    {
        var info = MediaNameParser.ParseMovie(name);
        Assert.Equal((title, year, (int?)null), (info.Title, info.Year, info.TmdbId));
    }

    [Theory]
    [InlineData("Tears.of.Steel", "Tears of Steel")]   // no spaces: dots are separators
    [InlineData("Mr. Robot", "Mr. Robot")]             // spaces: dots are punctuation
    [InlineData("Some_Movie_Title", "Some Movie Title")]
    [InlineData("Title -", "Title")]
    [InlineData("Too    many   spaces", "Too many spaces")]
    public void CleanTitle_tidies_separators(string raw, string expected)
    {
        Assert.Equal(expected, MediaNameParser.CleanTitle(raw));
    }
}
