using Layover.Core.Services;
using Layover.Infrastructure.Metadata;

namespace Layover.Infrastructure.Tests;

public class TmdbBrowseServiceTests
{
    private readonly FakeTmdbApi _api = new();
    private readonly FakeBrowseApi _browse = new();
    private readonly FakeImages _images = new();
    private readonly TmdbBrowseService _service;

    public TmdbBrowseServiceTests() => _service = new TmdbBrowseService(_api, _browse, _images);

    [Fact]
    public async Task Lists_drop_repeats_and_untitled_results()
    {
        _browse.Items.AddRange([
            new(BrowseKind.Movie, 1, "Alpha", 2001, null, null, null),
            new(BrowseKind.Show, 1, "Alpha the Series", 2010, null, null, null),   // same id, other kind: kept
            new(BrowseKind.Movie, 1, "Alpha", 2001, null, null, null),
            new(BrowseKind.Movie, 2, "", null, null, null, null),
        ]);

        var items = await _service.GetListAsync(BrowseList.Trending, 0);

        Assert.Equal(["Movie 1", "Show 1"], items.Select(i => $"{i.Kind} {i.TmdbId}"));
        Assert.Equal("list Trending 1", _browse.Calls.Single());   // page 0 becomes 1
    }

    [Fact]
    public async Task Blank_search_does_not_call_tmdb()
    {
        Assert.Empty(await _service.SearchAsync("   "));
        Assert.Empty(_browse.Calls);
        await _service.SearchAsync("  heat ");
        Assert.Equal("search heat 1", _browse.Calls.Single());
    }

    [Fact]
    public async Task Movie_details_come_from_the_metadata_api()
    {
        _api.MovieDetails[603] = new TmdbMovieDetails(603, "The Matrix", null, 1999, "Neo.", "Free your mind.", 136,
                                                      ["Action"], 8.2, "R", "/p.jpg", "/b.jpg");
        var details = await _service.GetDetailsAsync(BrowseKind.Movie, 603);
        Assert.Equal((BrowseKind.Movie, "The Matrix", 136, "R"), (details!.Kind, details.Title, details.RuntimeMinutes, details.Certification));
        Assert.Null(await _service.GetDetailsAsync(BrowseKind.Movie, 1));
    }

    [Fact]
    public async Task Show_details_come_from_the_browse_api()
    {
        await _service.GetDetailsAsync(BrowseKind.Show, 1396);
        Assert.Equal("show 1396", _browse.Calls.Single());
    }

    [Fact]
    public async Task Posters_are_cached_apart_for_movies_and_shows()
    {
        await _service.GetPosterAsync(BrowseKind.Movie, 5, "/m.jpg");
        await _service.GetPosterAsync(BrowseKind.Show, 5, "/t.jpg");
        await _service.GetBackdropAsync(BrowseKind.Show, 5, "/b.jpg");
        Assert.Equal(["/m.jpg w342 browse 5 movie-poster", "/t.jpg w342 browse 5 tv-poster", "/b.jpg w1280 browse 5 tv-backdrop"], _images.Calls);
    }

    private sealed class FakeBrowseApi : ITmdbBrowseApi
    {
        public List<BrowseItem> Items { get; } = [];
        public List<string> Calls { get; } = [];

        public Task<IReadOnlyList<BrowseItem>> GetListAsync(BrowseList list, int page, CancellationToken ct)
        {
            Calls.Add($"list {list} {page}");
            return Task.FromResult<IReadOnlyList<BrowseItem>>(Items);
        }

        public Task<IReadOnlyList<BrowseItem>> SearchAsync(string query, int page, CancellationToken ct)
        {
            Calls.Add($"search {query} {page}");
            return Task.FromResult<IReadOnlyList<BrowseItem>>(Items);
        }

        public Task<BrowseDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct)
        {
            Calls.Add($"show {tmdbId}");
            return Task.FromResult<BrowseDetails?>(null);
        }

        public Task<IReadOnlyList<BrowseItem>> GetSuggestionsAsync(BrowseKind kind, int tmdbId, bool similar, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<BrowseItem>>([]);
    }

    private sealed class FakeImages : IImageCache
    {
        public List<string> Calls { get; } = [];

        public Task<string?> GetOrDownloadAsync(string? tmdbPath, string size, string category, int tmdbId, string fileName, CancellationToken ct)
        {
            Calls.Add($"{tmdbPath} {size} {category} {tmdbId} {fileName}");
            return Task.FromResult<string?>(null);
        }

        public long SizeInBytes() => 0;
        public long Clear() => 0;
    }
}
