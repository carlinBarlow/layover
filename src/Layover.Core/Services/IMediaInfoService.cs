namespace Layover.Core.Services;

/// <summary>"1080p HEVC" and "AC3 5.1": what a file contains, read from the file itself.</summary>
/// <param name="AudioLanguages">Each audio track's language as the file gives it ("jpn"), null when it doesn't say.
/// Only filled by a fresh probe; null when not known.</param>
/// <param name="SubtitleLanguages">The same for subtitle tracks inside the file.</param>
public record MediaTechInfo(string? Video, string? Audio,
                            IReadOnlyList<string?>? AudioLanguages = null, IReadOnlyList<string?>? SubtitleLanguages = null);

/// <summary>
/// Reads a video file's streams. Implemented with LibVLC in the app, so the lower layers stay free of the player.
/// </summary>
public interface IMediaProbe
{
    /// <summary>Null when the file can't be read (missing, damaged, or the probe timed out).</summary>
    Task<MediaTechInfo?> ProbeAsync(string path, CancellationToken ct = default);
}

/// <summary>Movie tech info, probed on the first visit to the movie's page and then kept in the database.</summary>
public interface IMediaInfoService
{
    /// <summary>The saved info, or a fresh probe (saved for next time). Null when the file isn't reachable.</summary>
    Task<MediaTechInfo?> GetMovieTechInfoAsync(int movieId, CancellationToken ct = default);
}
