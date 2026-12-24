using Layover.Core;
using Layover.Core.Services;

namespace Layover.Core.Tests;

public class RecommendationsTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static TasteFact Movie(int id, bool watched = false, double progress = 0, int addedDaysAgo = 400, int? playedDaysAgo = null) =>
        new(BrowseKind.Movie, id, $"Movie {id}", Now.AddDays(-addedDaysAgo), playedDaysAgo is { } d ? Now.AddDays(-d) : null,
            Watched: watched, Progress: progress);

    private static TasteFact Show(int id, int episodes = 10, int watchedEpisodes = 0, bool started = false, int addedDaysAgo = 400,
                                  int? playedDaysAgo = null) =>
        new(BrowseKind.Show, id, $"Show {id}", Now.AddDays(-addedDaysAgo), playedDaysAgo is { } d ? Now.AddDays(-d) : null,
            Episodes: episodes, WatchedEpisodes: watchedEpisodes, Started: started || watchedEpisodes > 0);

    // ---------------------------------------------------------------- seeds

    [Fact]
    public void Movie_weights_follow_how_much_was_watched()
    {
        Assert.Equal((3, true), TasteSeeds.BaseWeight(Movie(1, watched: true), Now));
        Assert.Equal((2, true), TasteSeeds.BaseWeight(Movie(1, progress: 0.4), Now));
        Assert.Equal((1, false), TasteSeeds.BaseWeight(Movie(1, addedDaysAgo: 10), Now));
        Assert.Equal((1, false), TasteSeeds.BaseWeight(Movie(1, progress: 0.1, addedDaysAgo: 10), Now));   // barely started
        Assert.Null(TasteSeeds.BaseWeight(Movie(1, progress: 0.1), Now));
        Assert.Null(TasteSeeds.BaseWeight(Movie(1), Now));   // old and never played: says nothing
    }

    [Fact]
    public void Show_weights_follow_how_much_was_watched()
    {
        Assert.Equal((4, true), TasteSeeds.BaseWeight(Show(1, episodes: 10, watchedEpisodes: 6), Now));
        Assert.Equal((3, true), TasteSeeds.BaseWeight(Show(1, episodes: 10, watchedEpisodes: 5), Now));   // half isn't more than half
        Assert.Equal((2, true), TasteSeeds.BaseWeight(Show(1, started: true), Now));
        Assert.Equal((1, false), TasteSeeds.BaseWeight(Show(1, addedDaysAgo: 59), Now));
        Assert.Null(TasteSeeds.BaseWeight(Show(1, addedDaysAgo: 61), Now));
    }

    [Fact]
    public void Weights_halve_every_90_days_since_the_last_play()
    {
        var seeds = TasteSeeds.Pick([
            Movie(1, watched: true, playedDaysAgo: 0),
            Movie(2, watched: true, playedDaysAgo: 90),
            Movie(3, watched: true, playedDaysAgo: 180),
        ], Now);

        Assert.Equal([3.0, 1.5, 0.75], seeds.Select(s => Math.Round(s.Weight, 6)));
    }

    [Fact]
    public void Only_watched_movies_and_shows_with_watched_episodes_count_as_finished()
    {
        var seeds = TasteSeeds.Pick([Movie(1, watched: true), Movie(2, progress: 0.5), Show(3, watchedEpisodes: 1), Show(4, started: true)], Now)
            .ToDictionary(s => s.TmdbId);

        Assert.Equal([true, false, true, false], new[] { 1, 2, 3, 4 }.Select(id => seeds[id].Finished));
        Assert.True(seeds[2].WasWatched);
    }

    [Fact]
    public void Never_played_titles_age_from_when_they_were_added()
    {
        var seed = Assert.Single(TasteSeeds.Pick([Movie(1, addedDaysAgo: 45), Movie(2, watched: true), Movie(3, watched: true)], Now),
                                 s => s.TmdbId == 1);
        Assert.Equal(Math.Pow(0.5, 0.5), seed.Weight, 6);
        Assert.Equal(Now.AddDays(-45), seed.LastActivityUtc);
        Assert.False(seed.WasWatched);
    }

    [Fact]
    public void Pick_keeps_the_20_strongest_and_counts_a_title_once()
    {
        var facts = Enumerable.Range(1, 30).Select(i => Movie(i, watched: true, playedDaysAgo: i)).Append(Movie(1, watched: true, playedDaysAgo: 1));

        var seeds = TasteSeeds.Pick(facts, Now);

        Assert.Equal(TasteSeeds.MaxSeeds, seeds.Count);
        Assert.Equal(Enumerable.Range(1, 20), seeds.Select(s => s.TmdbId));   // most recent first
    }

    [Fact]
    public void Too_little_watched_gives_no_seeds()
    {
        Assert.Empty(TasteSeeds.Pick([Movie(1, watched: true), Movie(2, watched: true), Movie(3)], Now));   // movie 3 says nothing
        Assert.Equal(3, TasteSeeds.Pick([Movie(1, watched: true), Movie(2, watched: true), Show(3, watchedEpisodes: 1)], Now).Count);
    }

    // ---------------------------------------------------------------- ranking

    private static TasteSeed Seed(int id, double weight = 1, bool watched = true, BrowseKind kind = BrowseKind.Movie, int daysAgo = 1,
                                  bool? finished = null) =>
        new(kind, id, $"Seed {id}", weight, Now.AddDays(-daysAgo), watched, finished ?? watched);

    private static BrowseItem Item(int id, int votes = 500, double? rating = 7, BrowseKind kind = BrowseKind.Movie) =>
        new(kind, id, $"Title {id}", 2000, null, null, rating, votes);

    private static Dictionary<(BrowseKind, int), IReadOnlyList<BrowseItem>> Results(params (TasteSeed Seed, BrowseItem[] Items)[] lists) =>
        lists.ToDictionary(l => (l.Seed.Kind, l.Seed.TmdbId), l => (IReadOnlyList<BrowseItem>)l.Items);

    private static readonly IReadOnlySet<(BrowseKind, int)> Nothing = new HashSet<(BrowseKind, int)>();

    [Fact]
    public void Position_factor_falls_from_1_to_a_half_at_the_20th()
    {
        Assert.Equal(1.0, RecommendationRanker.PositionFactor(0));
        Assert.Equal(0.5, RecommendationRanker.PositionFactor(19));
        Assert.Equal(0.5, RecommendationRanker.PositionFactor(40));
        Assert.True(RecommendationRanker.PositionFactor(9) > RecommendationRanker.PositionFactor(10));
    }

    [Fact]
    public void A_title_several_seeds_point_to_comes_first()
    {
        var (a, b) = (Seed(1, weight: 3), Seed(2, weight: 2));
        var ranked = RecommendationRanker.Rank([a, b], Results(
            (a, [Item(10), Item(20)]),
            (b, [Item(30), Item(20)])), Nothing, BrowseKind.Movie);

        // 20: 3 x (1 - 0.5/19) + 2 x (1 - 0.5/19); 10: 3; 30: 2
        Assert.Equal([20, 10, 30], ranked.Select(r => r.Item.TmdbId));
        Assert.Equal(5 * (1 - 0.5 / 19), ranked[0].Score, 6);
        Assert.Equal([1, 2], ranked[0].Because.Select(s => s.TmdbId));   // strongest contribution first
    }

    [Fact]
    public void Owned_requested_hidden_and_seed_titles_are_left_out()
    {
        var (a, b) = (Seed(1), Seed(2));
        var excluded = new HashSet<(BrowseKind, int)> { (BrowseKind.Movie, 10) };
        var ranked = RecommendationRanker.Rank([a, b], Results(
            (a, [Item(10), Item(2), Item(11)]),   // 2 is the other seed
            (b, [Item(12)])), excluded, BrowseKind.Movie);

        Assert.Equal([11, 12], ranked.Select(r => r.Item.TmdbId).Order());
    }

    [Fact]
    public void Few_votes_wrong_kind_and_untitled_results_are_dropped_but_still_take_their_place()
    {
        var a = Seed(1);
        var ranked = RecommendationRanker.Rank([a], Results(
            (a, [Item(10, votes: 49), Item(11, kind: BrowseKind.Show), new BrowseItem(BrowseKind.Movie, 12, "", null, null, null, 8, 900), Item(13)])),
            Nothing, BrowseKind.Movie);

        var only = Assert.Single(ranked);
        Assert.Equal(13, only.Item.TmdbId);
        Assert.Equal(RecommendationRanker.PositionFactor(3), only.Score, 6);   // fourth in TMDB's list
    }

    [Fact]
    public void Equal_scores_fall_back_to_the_tmdb_rating()
    {
        var (a, b) = (Seed(1), Seed(2));
        var ranked = RecommendationRanker.Rank([a, b], Results((a, [Item(10, rating: 6)]), (b, [Item(20, rating: 8.5)])), Nothing, BrowseKind.Movie);
        Assert.Equal([20, 10], ranked.Select(r => r.Item.TmdbId));
    }

    [Fact]
    public void Rank_stops_at_the_row_size()
    {
        var a = Seed(1);
        var ranked = RecommendationRanker.Rank([a], Results((a, Enumerable.Range(100, 30).Select(i => Item(i)).ToArray())), Nothing, BrowseKind.Movie);
        Assert.Equal(RecommendationRanker.RowSize, ranked.Count);
        Assert.Equal(100, ranked[0].Item.TmdbId);
    }

    [Fact]
    public void Reason_names_at_most_two_seeds_with_a_fitting_verb()
    {
        Assert.Equal("Because you watched Inception", RecommendationRanker.ReasonText([Seed(1) with { Title = "Inception" }]));
        Assert.Equal("Because you watched Inception and Heat", RecommendationRanker.ReasonText([
            Seed(1) with { Title = "Inception" }, Seed(2) with { Title = "Heat" }, Seed(3) with { Title = "Up" }]));
        Assert.Equal("Because you watched Inception", RecommendationRanker.ReasonText([
            Seed(1) with { Title = "Inception" }, Seed(2, watched: false) with { Title = "Heat" }]));
        Assert.Equal("Because you added Heat", RecommendationRanker.ReasonText([Seed(2, watched: false) with { Title = "Heat" }]));
        Assert.Equal("", RecommendationRanker.ReasonText([]));
    }

    [Fact]
    public void Because_rows_use_the_most_recent_finished_seeds_of_kinds_shown()
    {
        var seeds = new[]
        {
            Seed(1, weight: 3, daysAgo: 30),
            Seed(2, weight: 1, daysAgo: 2, watched: false),   // only added
            Seed(6, weight: 2, daysAgo: 0, finished: false),  // stopped part way
            Seed(3, weight: 2, daysAgo: 5),
            Seed(4, weight: 3, daysAgo: 1, kind: BrowseKind.Show),
            Seed(5, weight: 3, daysAgo: 10),
        };

        Assert.Equal([3, 5], RecommendationRanker.BecauseSeeds(seeds, k => k == BrowseKind.Movie).Select(s => s.TmdbId));
        Assert.Equal([4, 3], RecommendationRanker.BecauseSeeds(seeds, _ => true).Select(s => s.TmdbId));
    }

    [Fact]
    public void Because_row_titles_name_the_seed()
    {
        Assert.Equal("Because you watched Seed 1", new BecauseRow(Seed(1), []).Title);
    }
}
