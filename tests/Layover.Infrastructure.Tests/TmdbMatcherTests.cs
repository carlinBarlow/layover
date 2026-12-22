using Layover.Infrastructure.Metadata;

namespace Layover.Infrastructure.Tests;

public class TmdbMatcherTests
{
    private static TmdbSearchResult R(int id, string title, int? year, string? original = null) =>
        new(id, title, original, year, null, null);

    [Fact]
    public void Picks_exact_title_and_year()
    {
        var results = new[] { R(1, "Sintel", 2010), R(2, "Sintel 2", 2010) };
        Assert.Equal(1, TmdbMatcher.PickBest(results, "Sintel", 2010)?.Id);
    }

    [Fact]
    public void Prefers_exact_title_over_tmdb_ranking()
    {
        var results = new[] { R(1, "Heat Wave", 1995), R(2, "Heat", 1995) };
        Assert.Equal(2, TmdbMatcher.PickBest(results, "Heat", 1995)?.Id);
    }

    [Fact]
    public void Accepts_a_release_one_year_off()
    {
        var results = new[] { R(1, "Big Buck Bunny", 2008) };
        Assert.Equal(1, TmdbMatcher.PickBest(results, "Big Buck Bunny", 2007)?.Id);
    }

    [Fact]
    public void Prefers_exact_year_when_titles_tie()
    {
        // Remakes share a title; the year decides
        var results = new[] { R(1, "Dune", 2020), R(2, "Dune", 2021) };
        Assert.Equal(2, TmdbMatcher.PickBest(results, "Dune", 2021)?.Id);
    }

    [Fact]
    public void Rejects_results_far_from_the_year()
    {
        var results = new[] { R(1, "Test Show", 1987) };
        Assert.Null(TmdbMatcher.PickBest(results, "Test Show", 2020));
    }

    [Fact]
    public void Rejects_results_without_a_date_when_a_year_is_known()
    {
        Assert.Null(TmdbMatcher.PickBest([R(1, "Mystery", null)], "Mystery", 2015));
    }

    [Fact]
    public void Without_a_year_takes_exact_title_then_top_result()
    {
        Assert.Equal(2, TmdbMatcher.PickBest([R(1, "Alien Resurrection", 1997), R(2, "Alien", 1979)], "Alien", null)?.Id);
        Assert.Equal(1, TmdbMatcher.PickBest([R(1, "Something Else", 1997)], "Alien", null)?.Id);
    }

    [Fact]
    public void Matches_on_original_title()
    {
        var results = new[] { R(1, "Spirited Away", 2001, original: "千と千尋の神隠し"), R(2, "Amélie", 2001, original: "Le Fabuleux Destin d'Amélie Poulain") };
        Assert.Equal(2, TmdbMatcher.PickBest(results, "Le Fabuleux Destin d'Amelie Poulain", 2001)?.Id);
    }

    [Fact]
    public void Empty_results_give_null()
    {
        Assert.Null(TmdbMatcher.PickBest([], "Anything", null));
    }

    [Theory]
    [InlineData("Star Wars: Episode IV – A New Hope", "star wars episode iv a new hope")]
    [InlineData("Fast & Furious", "fast and furious")]
    [InlineData("Amélie", "amelie")]
    [InlineData("  Mr. Robot ", "mr robot")]
    [InlineData("S.W.A.T.", "s w a t")]
    public void Normalize_ignores_punctuation_case_and_accents(string input, string expected)
    {
        Assert.Equal(expected, TmdbMatcher.Normalize(input));
    }
}
