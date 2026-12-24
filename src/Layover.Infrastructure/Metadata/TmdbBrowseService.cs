using Layover.Core.Services;

namespace Layover.Infrastructure.Metadata;

/// <summary>
/// <see cref="IBrowseService"/> over TMDB. Posters go in the image cache under "browse", so Clear image cache
/// removes them too, and a title seen once keeps its poster offline.
/// </summary>
public sealed class TmdbBrowseService(ITmdbApi api, ITmdbBrowseApi browse, IImageCache images) : IBrowseService
{
    private const string Category = "browse";

    public bool IsAvailable => api.IsConfigured;

    public async Task<IReadOnlyList<BrowseItem>> GetListAsync(BrowseList list, int page = 1, CancellationToken ct = default) =>
        Distinct(await browse.GetListAsync(list, Math.Max(page, 1), ct));

    public async Task<IReadOnlyList<BrowseItem>> SearchAsync(string query, int page = 1, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        return Distinct(await browse.SearchAsync(query, Math.Max(page, 1), ct));
    }

    public async Task<BrowseDetails?> GetDetailsAsync(BrowseKind kind, int tmdbId, CancellationToken ct = default)
    {
        if (kind == BrowseKind.Show) return await browse.GetShowDetailsAsync(tmdbId, ct);

        var m = await api.GetMovieAsync(tmdbId, ct);
        return m is null ? null : new BrowseDetails(
            BrowseKind.Movie, m.Id, m.Title, m.Year, m.Overview, m.Tagline, m.RuntimeMinutes, m.Genres, m.Rating,
            m.Certification, m.PosterPath, m.BackdropPath, OriginalLanguage: m.OriginalLanguage, IsAnimation: m.IsAnimation);
    }

    public Task<string?> GetPosterAsync(BrowseKind kind, int tmdbId, string? posterPath, CancellationToken ct = default) =>
        images.GetOrDownloadAsync(posterPath, "w342", Category, tmdbId, Prefix(kind) + "poster", ct);

    public Task<string?> GetBackdropAsync(BrowseKind kind, int tmdbId, string? backdropPath, CancellationToken ct = default) =>
        images.GetOrDownloadAsync(backdropPath, "w1280", Category, tmdbId, Prefix(kind) + "backdrop", ct);

    // Movie and show ids overlap on TMDB, and both share the tmdbId folder
    private static string Prefix(BrowseKind kind) => kind == BrowseKind.Movie ? "movie-" : "tv-";

    // TMDB's paged lists can repeat a title when rankings move between pages
    private static IReadOnlyList<BrowseItem> Distinct(IEnumerable<BrowseItem> items) =>
        items.Where(i => i.Title.Length > 0).DistinctBy(i => (i.Kind, i.TmdbId)).ToList();
}
