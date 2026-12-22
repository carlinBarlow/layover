using Layover.Core.Models;

namespace Layover.Core.Services;

public interface IMetadataService
{
    /// <summary>
    /// Looks up every Pending movie and series on TMDB, downloads their images, and fills in details for new
    /// episodes of shows that are already matched. Returns null when it did nothing because there is no API key,
    /// TMDB can't be reached (offline is normal), or another run is already in progress.
    /// </summary>
    Task<MetadataSummary?> ProcessPendingAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default);

    /// <summary>Searches TMDB for the Fix Match dialog. <paramref name="kind"/> picks movie or TV search.</summary>
    Task<IReadOnlyList<MatchCandidate>> SearchAsync(LibraryKind kind, string query, int? year, CancellationToken ct = default);

    /// <summary>Applies a hand picked match to a Movie (Movies) or Series (TvShows) and marks it Manual.</summary>
    Task ApplyMatchAsync(LibraryKind kind, int itemId, int tmdbId, CancellationToken ct = default);

    /// <summary>
    /// Fetches details again for one movie or show (its known TMDB id, or a fresh search if it has none) and keeps
    /// a Manual match Manual. Returns false if TMDB still has no match. Throws <see cref="InvalidOperationException"/>
    /// with a message for the user when TMDB can't be reached.
    /// </summary>
    Task<bool> RefreshAsync(LibraryKind kind, int itemId, CancellationToken ct = default);

    /// <summary>True when TMDB is reachable and the API key is accepted.</summary>
    Task<bool> TestConnectionAsync(CancellationToken ct = default);

    /// <summary>For the Settings page: whether TMDB answers, and if not, why.</summary>
    /// <param name="apiKeyToTry">A key typed but not saved yet; null to use the current key.</param>
    Task<TmdbConnection> CheckConnectionAsync(string? apiKeyToTry = null, CancellationToken ct = default);

    /// <summary>
    /// Fetches details again for every movie and show, whatever its status: picks up a new metadata language,
    /// retries "not found" items, and downloads any images missing from the cache. Returns null in the same
    /// cases as <see cref="ProcessPendingAsync"/>.
    /// </summary>
    Task<MetadataSummary?> RefreshAllAsync(IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
}

public enum TmdbConnection
{
    Connected,
    NoKey,
    /// <summary>No internet, TMDB down, or a captive portal (plane wifi before you've paid).</summary>
    Unreachable,
    KeyRejected,
}

public record MatchCandidate(int TmdbId, string Title, int? Year, string? Overview, string? PosterUrl);

/// <param name="Matched">Movies and series matched in this run.</param>
/// <param name="NotFound">Items TMDB had no confident match for (they show a placeholder until fixed by hand).</param>
/// <param name="Failed">Items left Pending because a request failed; they are retried next time.</param>
/// <param name="EpisodesUpdated">Episodes that got a title, overview or still.</param>
public record MetadataSummary(int Matched, int NotFound, int Failed, int EpisodesUpdated, TimeSpan Duration);
