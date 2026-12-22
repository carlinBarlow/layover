using Layover.Core.Services;

namespace Layover.Core.Tests;

public sealed class LibrarySearchTests
{
    private static SearchEntry Movie(string title, int id = 1) => new(LibraryItemKind.Movie, id, title, null, null);
    private static SearchEntry Show(string title, int id = 1) => new(LibraryItemKind.Series, id, title, null, null);
    private static SearchEntry Episode(string title, int id = 1) => new(LibraryItemKind.Episode, id, title, null, null, 9, 1);

    private static string[] Titles(IEnumerable<SearchEntry> entries, string query) =>
        LibrarySearch.Find(entries, query).Select(r => r.Entry.Title).ToArray();

    [Theory]
    [InlineData("Amélie", "amelie")]
    [InlineData("Ocean's Eleven", "oceans eleven")]
    [InlineData("  Star Wars: Episode IV - A New Hope!  ", "star wars episode iv a new hope")]
    [InlineData("WALL·E", "wall e")]
    [InlineData("", "")]
    public void Normalize_lowercases_and_drops_accents_and_punctuation(string text, string expected) =>
        Assert.Equal(expected, LibrarySearch.Normalize(text));

    [Fact]
    public void A_blank_query_finds_nothing() =>
        Assert.Empty(LibrarySearch.Find([Movie("Alien")], "   "));

    [Fact]
    public void Matches_rank_exact_then_prefix_then_word_then_anywhere()
    {
        var entries = new[] { Movie("Aliens Revenge"), Movie("The Alien Within"), Movie("Alien"), Movie("Galiens"), Movie("Heat") };

        Assert.Equal(["Alien", "Aliens Revenge", "The Alien Within", "Galiens"], Titles(entries, "alien"));
    }

    [Fact]
    public void Accents_case_and_apostrophes_do_not_matter()
    {
        var entries = new[] { Movie("Amélie"), Movie("Ocean's Eleven") };

        Assert.Equal(["Amélie"], Titles(entries, "AMELIE"));
        Assert.Equal(["Ocean's Eleven"], Titles(entries, "oceans"));
    }

    [Fact]
    public void Spaces_can_be_left_out_and_words_given_in_any_order()
    {
        var entries = new[] { Movie("Spider Man"), Movie("The Lord of the Rings") };

        Assert.Equal(["Spider Man"], Titles(entries, "spiderman"));
        Assert.Equal(["The Lord of the Rings"], Titles(entries, "rings lord"));
    }

    [Fact]
    public void Results_are_grouped_movies_then_shows_then_episodes()
    {
        var entries = new[] { Episode("Pilot of Doom"), Show("Doom Patrol"), Movie("Doom") };

        var kinds = LibrarySearch.Find(entries, "doom").Select(r => r.Entry.Kind);

        Assert.Equal([LibraryItemKind.Movie, LibraryItemKind.Series, LibraryItemKind.Episode], kinds);
    }

    [Fact]
    public void Each_kind_is_capped()
    {
        var entries = Enumerable.Range(1, 20).Select(i => Episode($"Part {i}", i))
            .Append(Movie("Part One"));

        var results = LibrarySearch.Find(entries, "part", perKind: 5);

        Assert.Equal(6, results.Count);
        Assert.Single(results, r => r.Entry.Kind == LibraryItemKind.Movie);
    }

    [Fact]
    public void Shorter_titles_come_first_among_equal_matches() =>
        Assert.Equal(["Up", "Up in the Air"], Titles([Movie("Up in the Air"), Movie("Up")], "u"));
}
