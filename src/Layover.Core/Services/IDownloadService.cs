using Layover.Core.Downloads;

namespace Layover.Core.Services;

/// <summary>
/// Hands download requests to Radarr (movies) and Sonarr (shows) running on this PC, and reads back their
/// progress. Layover never downloads anything itself; Radarr and Sonarr save into a library folder and the
/// folder watcher picks the file up.
/// </summary>
/// <remarks>Network failures throw <see cref="ArrException"/> with a message for the user.</remarks>
public interface IDownloadService
{
    /// <summary>True when an API key is saved for this app.</summary>
    bool IsConfigured(ArrApp app);

    /// <summary>True when Radarr or Sonarr is set up, which is when Browse shows.</summary>
    bool AnyConfigured { get; }

    /// <summary>Checks an address and key. Never throws for network problems; the result says what went wrong.</summary>
    /// <param name="apiKey">A key typed but not saved yet; null uses the saved key.</param>
    Task<ArrConnection> TestConnectionAsync(ArrApp app, string url, string? apiKey, CancellationToken ct = default);

    /// <summary>Quality profiles, root folders and the folder naming format.</summary>
    Task<ArrOptions> GetOptionsAsync(ArrApp app, CancellationToken ct = default);

    Task<DownloadStatus> GetMovieStatusAsync(int tmdbId, CancellationToken ct = default);
    Task<DownloadStatus> GetSeriesStatusAsync(int tvdbId, CancellationToken ct = default);

    /// <summary>Adds a movie to Radarr and starts a search for it.</summary>
    Task<AddOutcome> AddMovieAsync(int tmdbId, RequestOptions? options = null, CancellationToken ct = default);

    /// <summary>Adds a show to Sonarr, monitoring the chosen seasons, and searches for their episodes.</summary>
    /// <param name="tvdbId">Sonarr finds shows by TheTVDB id; TMDB gives it in a show's external ids.</param>
    Task<AddOutcome> AddSeriesAsync(int tvdbId, SeasonChoice seasons, IReadOnlyList<int>? picked = null,
                                    RequestOptions? options = null, CancellationToken ct = default);

    /// <summary>
    /// Creates or updates Layover's language rules in Radarr or Sonarr: custom formats named "Layover: ..." and
    /// a profile per original language ("Layover Korean"), copied from the chosen profile. Nothing else is
    /// changed. Returns what was done, for the user.
    /// </summary>
    Task<string> SetUpLanguageRulesAsync(ArrApp app, CancellationToken ct = default);

    /// <summary>
    /// Releases Radarr or Sonarr can find for a movie or one season of a show, for picking by hand. A title not
    /// added yet is added first without searching or monitoring, so nothing downloads unless a release is picked.
    /// </summary>
    /// <param name="id">TMDB id for a movie, TheTVDB id for a show.</param>
    Task<IReadOnlyList<ReleaseInfo>> FindReleasesAsync(ArrApp app, int id, int? season, RequestOptions? options = null, CancellationToken ct = default);

    /// <summary>Downloads a release found by <see cref="FindReleasesAsync"/>, and monitors the movie or season.</summary>
    Task<AddOutcome> GrabReleaseAsync(ArrApp app, int id, int? season, ReleaseInfo release, CancellationToken ct = default);

    /// <summary>
    /// For a download that arrived in the wrong languages: marks it failed (Radarr or Sonarr blocklists that
    /// release), has Radarr or Sonarr delete the files it imported, and searches again.
    /// </summary>
    Task<AddOutcome> ReplaceDownloadAsync(ArrApp app, string downloadId, CancellationToken ct = default);

    /// <summary>
    /// For a show Sonarr already has: starts monitoring more seasons and searches for their episodes. Seasons
    /// already monitored are left as they are.
    /// </summary>
    Task<AddOutcome> AddSeasonsAsync(int tvdbId, IReadOnlyList<int> seasons, CancellationToken ct = default);

    /// <summary>
    /// For a show already in the library: asks Sonarr for more seasons of it. If Sonarr has the show, this is
    /// <see cref="AddSeasonsAsync"/>. If not (the files were added by hand), the show is added with its existing
    /// library folder as its path, so Sonarr adopts the episodes already there, monitoring only the chosen seasons.
    /// Fails with a message when the folder's parent isn't one of Sonarr's root folders.
    /// </summary>
    Task<AddOutcome> RequestLibrarySeasonsAsync(int tvdbId, string showFolder, IReadOnlyList<int> seasons, CancellationToken ct = default);

    /// <summary>
    /// Takes a movie back out of Radarr: stops and removes its downloads (from the download client too), then
    /// removes the movie. Files already imported are never deleted.
    /// </summary>
    Task<CancelOutcome> CancelMovieAsync(int tmdbId, CancellationToken ct = default);

    /// <summary>
    /// Stops a show's downloads. With nothing downloaded yet, the show is taken back out of Sonarr like a movie.
    /// Once some episodes are downloaded, it stays in Sonarr and only its unfinished seasons are switched off
    /// (see <see cref="CancelOutcome.SeasonsStopped"/>). Episodes already in the library always stay.
    /// </summary>
    Task<CancelOutcome> CancelSeriesAsync(int tvdbId, CancellationToken ct = default);

    /// <summary>
    /// After Delete from library: takes the movie (Radarr) or show (Sonarr) out of the app, stopping anything
    /// still downloading for it, so it isn't downloaded again. Found by its folder, or else its TMDB id.
    /// Radarr and Sonarr are never asked to delete files. False when the app isn't set up or doesn't have it.
    /// </summary>
    /// <param name="folder">The movie's or show's folder in the library.</param>
    Task<bool> ForgetAsync(ArrApp app, int? tmdbId, string folder, CancellationToken ct = default);

    /// <summary>
    /// TMDB ids of every movie in Radarr and every show in Sonarr, so recommendations can leave out what is
    /// already requested. An app that isn't set up gives an empty set. Sonarr versions that don't give a show's
    /// TMDB id leave it out.
    /// </summary>
    Task<RequestedIds> GetRequestedIdsAsync(CancellationToken ct = default);

    /// <summary>Everything downloading or waiting, from both apps (an app that isn't set up is skipped).</summary>
    Task<IReadOnlyList<QueueItem>> GetQueueAsync(CancellationToken ct = default);

    /// <summary>Downloads moved into the library since a time, newest first.</summary>
    Task<IReadOnlyList<ImportedItem>> GetImportsSinceAsync(DateTime sinceUtc, CancellationToken ct = default);
}

public record RequestedIds(IReadOnlySet<int> Movies, IReadOnlySet<int> Shows)
{
    public static readonly RequestedIds None = new(new HashSet<int>(), new HashSet<int>());
}
