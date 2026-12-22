using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Library;

/// <summary>
/// Probes a movie file once and keeps the result in Movie.VideoInfo / AudioInfo, so later visits (and visits
/// while the drive is unplugged) show it without touching the file.
/// </summary>
public sealed class MediaInfoService(IDbContextFactory<LayoverDbContext> dbFactory, IMediaProbe probe,
                                     ILogger<MediaInfoService>? log = null) : IMediaInfoService
{
    private readonly ILogger _log = log ?? NullLogger<MediaInfoService>.Instance;

    public async Task<MediaTechInfo?> GetMovieTechInfoAsync(int movieId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var movie = await db.Movies.FirstOrDefaultAsync(m => m.Id == movieId, ct);
        if (movie is null) return null;
        if (movie.VideoInfo is not null || movie.AudioInfo is not null) return new(movie.VideoInfo, movie.AudioInfo);
        if (!File.Exists(movie.FilePath)) return null;

        var info = await probe.ProbeAsync(movie.FilePath, ct);
        if (info is null || (info.Video is null && info.Audio is null))
        {
            _log.LogDebug("No stream info for {Path}", movie.FilePath);
            return null;
        }

        movie.VideoInfo = info.Video;
        movie.AudioInfo = info.Audio;
        await db.SaveChangesAsync(ct);
        return info;
    }
}
