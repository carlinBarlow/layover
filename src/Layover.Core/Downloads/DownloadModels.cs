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
public record DownloadStatus(RequestState State, double Progress = 0, string? Detail = null, IReadOnlyList<int>? MonitoredSeasons = null)
{
    public static readonly DownloadStatus None = new(RequestState.NotRequested);

    // By value, seasons included, so the same answer twice doesn't count as a change
    public virtual bool Equals(DownloadStatus? other) =>
        other is not null && State == other.State && Progress.Equals(other.Progress) && Detail == other.Detail
        && (MonitoredSeasons ?? []).SequenceEqual(other.MonitoredSeasons ?? []);

    public override int GetHashCode() => HashCode.Combine(State, Progress, Detail, MonitoredSeasons?.Count ?? 0);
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
public record ImportedItem(ArrApp App, int Id, string Title, string? Episode, DateTime DateUtc);

/// <summary>Radarr or Sonarr could not be reached or refused a request. The message is written for the user.</summary>
public class ArrException(string message, Exception? inner = null) : Exception(message, inner);
