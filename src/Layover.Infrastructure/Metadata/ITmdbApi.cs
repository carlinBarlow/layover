using Layover.Core.Services;

namespace Layover.Infrastructure.Metadata;

/// <summary>
/// The few TMDB calls Layover needs, returning our own records. Keeps TMDbLib types inside <see cref="TmdbApi"/>
/// and lets the metadata service be tested with a fake.
/// </summary>
public interface ITmdbApi
{
    /// <summary>True when an API key is available (Settings or the TMDB_API_KEY environment variable).</summary>
    bool IsConfigured { get; }

    Task<bool> TestConnectionAsync(CancellationToken ct);

    /// <summary>Like <see cref="TestConnectionAsync"/>, but says why it failed.</summary>
    /// <param name="apiKeyToTry">A key typed in Settings but not saved yet; null to use the current key.</param>
    Task<TmdbConnection> CheckConnectionAsync(string? apiKeyToTry, CancellationToken ct);

    Task<IReadOnlyList<TmdbSearchResult>> SearchMoviesAsync(string query, int? year, CancellationToken ct);
    Task<IReadOnlyList<TmdbSearchResult>> SearchTvAsync(string query, int? year, CancellationToken ct);

    /// <summary>Null when TMDB has no movie with this id.</summary>
    Task<TmdbMovieDetails?> GetMovieAsync(int tmdbId, CancellationToken ct);

    /// <summary>Null when TMDB has no show with this id.</summary>
    Task<TmdbShowDetails?> GetShowAsync(int tmdbId, CancellationToken ct);

    /// <summary>Null when TMDB doesn't know this season.</summary>
    Task<TmdbSeasonDetails?> GetSeasonAsync(int showTmdbId, int seasonNumber, CancellationToken ct);
}

/// <summary>TMDB's lists and search for the Browse page. Implemented by <see cref="TmdbApi"/>.</summary>
public interface ITmdbBrowseApi
{
    Task<IReadOnlyList<Core.Services.BrowseItem>> GetListAsync(Core.Services.BrowseList list, int page, CancellationToken ct);

    /// <summary>Movies and shows only; people are dropped.</summary>
    Task<IReadOnlyList<Core.Services.BrowseItem>> SearchAsync(string query, int page, CancellationToken ct);

    /// <summary>A show with its seasons and TheTVDB id (which Sonarr needs). Null when TMDB has no such show.</summary>
    Task<Core.Services.BrowseDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct);

    /// <summary>
    /// TMDB's first page of suggestions for a movie or show (up to 20), in TMDB's order. <paramref name="similar"/>
    /// asks the "similar" list (same genres and keywords) rather than "recommendations" (what viewers also liked).
    /// Adult titles are dropped.
    /// </summary>
    Task<IReadOnlyList<Core.Services.BrowseItem>> GetSuggestionsAsync(Core.Services.BrowseKind kind, int tmdbId, bool similar, CancellationToken ct);
}

/// <param name="Title">Movie title or show name.</param>
public record TmdbSearchResult(int Id, string Title, string? OriginalTitle, int? Year, string? Overview, string? PosterPath);

public record TmdbMovieDetails(
    int Id, string Title, string? OriginalTitle, int? Year, string? Overview, string? Tagline, int? RuntimeMinutes,
    IReadOnlyList<string> Genres, double? Rating, string? Certification, string? PosterPath, string? BackdropPath,
    string? OriginalLanguage = null, bool IsAnimation = false);

public record TmdbShowDetails(
    int Id, string Name, int? Year, string? Overview, IReadOnlyList<string> Genres, double? Rating,
    string? ContentRating, string? PosterPath, string? BackdropPath);

public record TmdbSeasonDetails(int SeasonNumber, string? Name, string? Overview, string? PosterPath,
                                IReadOnlyList<TmdbEpisodeDetails> Episodes);

public record TmdbEpisodeDetails(int EpisodeNumber, string? Name, string? Overview, DateOnly? AirDate,
                                 int? RuntimeMinutes, string? StillPath);
