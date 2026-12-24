namespace Layover.Core.Services;

public enum BrowseKind { Movie, Show }

/// <summary>The lists on the Browse page.</summary>
public enum BrowseList { Trending, PopularMovies, PopularShows, TopRatedMovies, TopRatedShows }

/// <summary>A movie or show from TMDB that may or may not be in the library.</summary>
/// <param name="PosterPath">TMDB image path ("/abc.jpg"); turn it into a file with <see cref="IBrowseService.GetPosterAsync"/>.</param>
/// <param name="VoteCount">How many TMDB users rated it; recommendations drop titles with very few.</param>
public record BrowseItem(BrowseKind Kind, int TmdbId, string Title, int? Year, string? Overview, string? PosterPath, double? Rating,
                         int VoteCount = 0);

/// <param name="EpisodeCount">TMDB's count, which includes announced episodes that haven't aired yet.</param>
public record BrowseSeason(int Number, string Name, int EpisodeCount, int? Year);

/// <summary>An episode by number: "season 5, episode 3".</summary>
public record EpisodeRef(int Season, int Episode);

/// <summary>A movie or show page on Browse. Image paths are TMDB paths, as on <see cref="BrowseItem"/>.</summary>
/// <param name="TvdbId">Shows only: Sonarr's id for the show. Null when TMDB doesn't know it.</param>
/// <param name="Seasons">Shows only.</param>
/// <param name="LastAired">Shows only: the latest episode that has aired, so a season still airing isn't counted as complete. Null when unknown.</param>
public record BrowseDetails(
    BrowseKind Kind, int TmdbId, string Title, int? Year, string? Overview, string? Tagline, int? RuntimeMinutes,
    IReadOnlyList<string> Genres, double? Rating, string? Certification, string? PosterPath, string? BackdropPath,
    int? TvdbId = null, IReadOnlyList<BrowseSeason>? Seasons = null, EpisodeRef? LastAired = null,
    string? OriginalLanguage = null, bool IsAnimation = false);

/// <summary>Finds movies and shows on TMDB for the Browse page. Needs a TMDB key and the internet.</summary>
public interface IBrowseService
{
    /// <summary>True when a TMDB key is available.</summary>
    bool IsAvailable { get; }

    /// <param name="page">1 based.</param>
    Task<IReadOnlyList<BrowseItem>> GetListAsync(BrowseList list, int page = 1, CancellationToken ct = default);

    /// <summary>Movies and shows matching a search (people are left out).</summary>
    Task<IReadOnlyList<BrowseItem>> SearchAsync(string query, int page = 1, CancellationToken ct = default);

    Task<BrowseDetails?> GetDetailsAsync(BrowseKind kind, int tmdbId, CancellationToken ct = default);

    /// <summary>A local copy of a poster, downloaded on first use. Null when there is none or it failed.</summary>
    Task<string?> GetPosterAsync(BrowseKind kind, int tmdbId, string? posterPath, CancellationToken ct = default);

    Task<string?> GetBackdropAsync(BrowseKind kind, int tmdbId, string? backdropPath, CancellationToken ct = default);
}
