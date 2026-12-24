using System.Text.Json.Serialization;
using Layover.Core.Downloads;

namespace Layover.Core.Services;

/// <summary>A download that arrived without the wanted audio or subtitles.</summary>
/// <param name="Paths">The files it brought (one for a movie or episode, several for a season pack).</param>
/// <param name="DownloadId">The download client's id, which Radarr or Sonarr needs to look for another release.</param>
/// <param name="Title">"Frieren S01E01", for the warning.</param>
/// <param name="Missing">"English subtitles", "Japanese audio".</param>
public record DownloadCheck(ArrApp App, string DownloadId, string Title, IReadOnlyList<string> Paths, IReadOnlyList<string> Missing,
                            DateTime CheckedUtc)
{
    public bool Covers(string filePath) => Paths.Any(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>"This download arrived without English subtitles."</summary>
    [JsonIgnore]
    public string Warning => $"This download arrived without {string.Join(" or ", Missing)}.";
}

/// <summary>Keeps <see cref="DownloadCheck"/>s until they are dealt with or a couple of months old.</summary>
public interface IDownloadCheckStore
{
    Task<IReadOnlyList<DownloadCheck>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Adds a check, or adds its files to one for the same download (a season pack arrives in parts).</summary>
    Task AddAsync(DownloadCheck check, CancellationToken ct = default);

    /// <summary>Forgets a download's check: another release was asked for, or the warning was dismissed.</summary>
    Task RemoveAsync(string downloadId, CancellationToken ct = default);
}
