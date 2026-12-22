using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Playback;

/// <summary>
/// Saves watch progress and track choices. The rules themselves live in <see cref="PlaybackRules"/>; this class
/// only loads and stores rows.
/// </summary>
public sealed class PlaybackStateService(IDbContextFactory<LayoverDbContext> dbFactory, TimeProvider? clock = null)
    : IPlaybackStateService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    // The player saves on a timer, on pause and on close. Two of those can overlap, and both would insert
    // the first row for an item, breaking the unique (Kind, MediaId) index. One writer at a time avoids that.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public async Task<PlaybackState> GetAsync(MediaKind kind, int mediaId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.PlaybackStates.AsNoTracking().FirstOrDefaultAsync(p => p.Kind == kind && p.MediaId == mediaId)
               ?? new PlaybackState { Kind = kind, MediaId = mediaId };
    }

    public Task SaveProgressAsync(MediaKind kind, int mediaId, long positionMs, long durationMs) =>
        UpdateAsync(kind, mediaId, s => PlaybackRules.ApplyProgress(s, positionMs, durationMs, _clock.GetUtcNow().UtcDateTime));

    public Task SetWatchedAsync(MediaKind kind, int mediaId, bool watched) =>
        UpdateAsync(kind, mediaId, s => PlaybackRules.SetWatched(s, watched));

    public Task SaveTrackPrefsAsync(MediaKind kind, int mediaId, int? audioTrackId, int? subtitleTrackId,
                                    string? externalSubtitlePath, long subtitleDelayMs) =>
        UpdateAsync(kind, mediaId, s =>
        {
            s.AudioTrackId = audioTrackId;
            s.SubtitleTrackId = subtitleTrackId;
            s.ExternalSubtitlePath = externalSubtitlePath;
            s.SubtitleDelayMs = subtitleDelayMs;
        });

    private async Task UpdateAsync(MediaKind kind, int mediaId, Action<PlaybackState> change)
    {
        await _writeLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var state = await db.PlaybackStates.FirstOrDefaultAsync(p => p.Kind == kind && p.MediaId == mediaId);
            if (state is null)
            {
                state = new PlaybackState { Kind = kind, MediaId = mediaId };
                db.PlaybackStates.Add(state);
            }
            change(state);
            await db.SaveChangesAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
