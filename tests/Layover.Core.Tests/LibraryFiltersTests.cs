using Layover.Core.Services;

namespace Layover.Core.Tests;

public sealed class LibraryFiltersTests
{
    private static PosterCardInfo Card(string title, int? year = null, string? genres = null,
                                       bool watched = false, bool started = false) =>
        new(LibraryItemKind.Movie, 1, title, title, year, null, null, DateTime.UnixEpoch, false, watched, 0, 0,
            genres, started);

    [Fact]
    public void Genres_are_split_on_commas_and_trimmed()
    {
        Assert.Equal(["Action", "Science Fiction"], LibraryFilters.GenresOf("Action, Science Fiction"));
        Assert.Empty(LibraryFilters.GenresOf(null));
        Assert.Empty(LibraryFilters.GenresOf(" , "));
    }

    [Fact]
    public void All_genres_are_listed_once_in_order_ignoring_case()
    {
        var cards = new[] { Card("A", genres: "Drama, Action"), Card("B", genres: "action, Comedy"), Card("C") };

        Assert.Equal(["Action", "Comedy", "Drama"], LibraryFilters.AllGenres(cards));
    }

    [Theory]
    [InlineData(1994, 1990)]
    [InlineData(2000, 2000)]
    [InlineData(2009, 2000)]
    [InlineData(1960, 1960)]
    [InlineData(1959, 0)]
    [InlineData(1925, 0)]
    public void Years_fall_into_decades_with_older_films_grouped(int year, int decade) =>
        Assert.Equal(decade, LibraryFilters.DecadeOf(year));

    [Fact]
    public void A_missing_year_has_no_decade() => Assert.Null(LibraryFilters.DecadeOf(null));

    [Fact]
    public void Decades_are_named_and_listed_newest_first()
    {
        var cards = new[] { Card("A", 1994), Card("B", 2021), Card("C", 1999), Card("D", 1950), Card("E") };

        Assert.Equal([2020, 1990, 0], LibraryFilters.AllDecades(cards));
        Assert.Equal("1990s", LibraryFilters.DecadeName(1990));
        Assert.Equal("Before 1960", LibraryFilters.DecadeName(0));
    }

    [Fact]
    public void Genre_and_decade_must_both_match()
    {
        var card = Card("A", 1994, "Drama, Crime");

        Assert.True(LibraryFilters.Matches(card, null, null, WatchedFilter.All));
        Assert.True(LibraryFilters.Matches(card, "crime", 1990, WatchedFilter.All));
        Assert.False(LibraryFilters.Matches(card, "Comedy", null, WatchedFilter.All));
        Assert.False(LibraryFilters.Matches(card, "Drama", 2000, WatchedFilter.All));
        Assert.False(LibraryFilters.Matches(Card("No year"), null, 1990, WatchedFilter.All));
    }

    [Fact]
    public void Watched_filter_separates_unwatched_in_progress_and_watched()
    {
        var fresh = Card("Fresh");
        var started = Card("Started", started: true);
        var done = Card("Done", watched: true);
        var all = new[] { fresh, started, done };

        string[] Pick(WatchedFilter f) => all.Where(c => LibraryFilters.Matches(c, null, null, f)).Select(c => c.Title).ToArray();

        Assert.Equal(["Fresh", "Started", "Done"], Pick(WatchedFilter.All));
        Assert.Equal(["Fresh", "Started"], Pick(WatchedFilter.Unwatched));
        Assert.Equal(["Started"], Pick(WatchedFilter.InProgress));
        Assert.Equal(["Done"], Pick(WatchedFilter.Watched));
    }
}
