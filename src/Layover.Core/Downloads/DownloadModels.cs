namespace Layover.Core.Downloads;

/// <summary>The two download managers Layover can hand requests to: Radarr for movies, Sonarr for shows.</summary>
public enum ArrApp { Radarr, Sonarr }

/// <summary>Which seasons of a show to download.</summary>
public enum SeasonChoice { All, First, Latest, Picked }

/// <summary>What Radarr or Sonarr knows about a title.</summary>
public enum RequestState
{
    /// <summary>Not in Radarr or Sonarr.</summary>
    NotRequested,

    /// <summary>Added and waiting for a release to turn up.</summary>
    Requested,

    /// <summary>In the download client's queue.</summary>
    Downloading,

    /// <summary>Radarr or Sonarr has the file; Layover picks it up on its next scan.</summary>
    Downloaded,
}

/// <param name="Message">Written for the user: "Connected to Radarr 5.14".</param>
public record ArrConnection(bool Ok, string Message, string? Version = null, bool KeyRejected = false);

public record ArrProfile(int Id, string Name)
{
    public override string ToString() => Name;
}

public record ArrRootFolder(string Path, long? FreeBytes)
{
    public override string ToString() => Path;
}

/// <summary>What Radarr or Sonarr offers for new titles.</summary>
/// <param name="FolderFormat">The folder naming format ("{Movie Title} ({Release Year})"), or null if unknown.</param>
public record ArrOptions(IReadOnlyList<ArrProfile> Profiles, IReadOnlyList<ArrRootFolder> RootFolders, string? FolderFormat);

public enum AddResult { Added, AlreadyRequested, NotFound, NotConfigured, Failed }

/// <param name="Message">Written for the user.</param>
public record AddOutcome(AddResult Result, string Message)
{
    public bool Ok => Result is AddResult.Added or AddResult.AlreadyRequested;
}

/// <param name="Cancelled">False when there was nothing to cancel (it wasn't in Radarr or Sonarr).</param>
/// <param name="DownloadsStopped">Queue items removed from the download client.</param>
/// <param name="SeasonsStopped">
/// Set when a show was kept in Sonarr because some of it is already downloaded: the unfinished seasons that were
/// switched off instead. Null when the title was removed outright.
/// </param>
public record CancelOutcome(bool Cancelled, int DownloadsStopped, IReadOnlyList<int>? SeasonsStopped = null);

/// <param name="Progress">0 to 1, for <see cref="RequestState.Downloading"/>.</param>
/// <param name="Detail">Extra words for the user ("4 of 10 episodes", "Waiting for a release").</param>
/// <param name="MonitoredSeasons">For a show Sonarr has: the season numbers it is set to download, in order.</param>
/// <param name="SeasonsDownloading">For a show: season number to download progress (0 to 1), for seasons with episodes in the queue.</param>
public record DownloadStatus(RequestState State, double Progress = 0, string? Detail = null, IReadOnlyList<int>? MonitoredSeasons = null,
                             IReadOnlyDictionary<int, double>? SeasonsDownloading = null)
{
    public static readonly DownloadStatus None = new(RequestState.NotRequested);

    // By value, seasons included, so the same answer twice doesn't count as a change
    public virtual bool Equals(DownloadStatus? other) =>
        other is not null && State == other.State && Progress.Equals(other.Progress) && Detail == other.Detail
        && (MonitoredSeasons ?? []).SequenceEqual(other.MonitoredSeasons ?? [])
        && SameSeasons(SeasonsDownloading, other.SeasonsDownloading);

    public override int GetHashCode() => HashCode.Combine(State, Progress, Detail, MonitoredSeasons?.Count ?? 0, SeasonsDownloading?.Count ?? 0);

    private static bool SameSeasons(IReadOnlyDictionary<int, double>? a, IReadOnlyDictionary<int, double>? b)
    {
        a ??= new Dictionary<int, double>();
        b ??= new Dictionary<int, double>();
        return a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value));
    }
}

/// <summary>One movie or episode in the download queue.</summary>
/// <param name="Episode">"S01E02" for an episode; null for a movie.</param>
/// <param name="Progress">0 to 1.</param>
/// <param name="Status">Written for the user: "Downloading", "Queued", "Importing".</param>
/// <param name="Problem">Why it is stuck, when Radarr or Sonarr says so.</param>
public record QueueItem(ArrApp App, int? TmdbId, int? TvdbId, string Title, string? Episode, double Progress,
                        string Status, TimeSpan? TimeLeft, string? Problem = null)
{
    public bool HasProblem => Problem is not null;
}

/// <summary>A download Radarr or Sonarr moved into the library.</summary>
/// <param name="Id">Radarr or Sonarr's history id, so the same import is reported once.</param>
/// <param name="Episode">"S01E02" for an episode; null for a movie.</param>
/// <param name="Path">Where the file landed, when Radarr or Sonarr says.</param>
/// <param name="DownloadId">The download client's id, shared by the grab and its imports (to find another release).</param>
/// <param name="OriginalLanguage">The title's original language as Radarr or Sonarr names it ("Japanese").</param>
public record ImportedItem(ArrApp App, int Id, string Title, string? Episode, DateTime DateUtc,
                           string? Path = null, string? DownloadId = null, string? OriginalLanguage = null);

/// <summary>Choices for one request; anything left out uses the saved settings.</summary>
/// <param name="ProfileId">The quality profile; null for the one chosen in Settings.</param>
/// <param name="Anime">Shows only: add with Sonarr's Anime series type.</param>
public record RequestOptions(int? ProfileId = null, bool Anime = false)
{
    public static readonly RequestOptions Default = new();
}

/// <summary>A release Radarr or Sonarr found, for picking by hand.</summary>
/// <param name="Languages">The languages Radarr or Sonarr read from the name.</param>
/// <param name="Rejections">Why Radarr or Sonarr wouldn't pick it on its own; it can still be downloaded.</param>
public record ReleaseInfo(string Guid, int IndexerId, string Title, string Indexer, long Size, int? Seeders, string? Quality,
                          int CustomFormatScore, IReadOnlyList<string> Languages, IReadOnlyList<string> Rejections, DateTime? PublishedUtc)
{
    public bool IsRejected => Rejections.Count > 0;

    /// <summary>"English subtitles", "Dual audio": what the name says, in plain words.</summary>
    public IReadOnlyList<string> Hints => ReleaseLanguageHints.Hints(Title);
}

/// <summary>Radarr or Sonarr could not be reached or refused a request. The message is written for the user.</summary>
public class ArrException(string message, Exception? inner = null) : Exception(message, inner);
