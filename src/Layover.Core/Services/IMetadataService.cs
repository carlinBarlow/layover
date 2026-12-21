using Layover.Core.Models;

namespace Layover.Core.Services;

public interface IMetadataService
{
    /// <summary>Looks up every Pending movie and series on TMDB and downloads their images. Does nothing when offline.</summary>
    Task ProcessPendingAsync(IProgress<ScanProgress>? progress, CancellationToken ct);

    /// <summary>Searches TMDB for the Fix Match dialog. <paramref name="kind"/> picks movie or TV search.</summary>
    Task<IReadOnlyList<MatchCandidate>> SearchAsync(LibraryKind kind, string query, int? year, CancellationToken ct);

    /// <summary>Applies a hand picked match to a Movie (Movies) or Series (TvShows) and marks it Manual.</summary>
    Task ApplyMatchAsync(LibraryKind kind, int itemId, int tmdbId, CancellationToken ct);

    /// <summary>True when TMDB is reachable and the API key is accepted.</summary>
    Task<bool> TestConnectionAsync(CancellationToken ct);
}

public record MatchCandidate(int TmdbId, string Title, int? Year, string? Overview, string? PosterUrl);
