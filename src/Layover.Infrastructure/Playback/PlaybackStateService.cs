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

    public async Task SetWatchedAsync(MediaKind kind, IReadOnlyCollection<int> mediaIds, bool watched)
    {
        if (mediaIds.Count == 0) return;
        await _writeLock.WaitAsync();
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var existing = await db.PlaybackStates.Where(p => p.Kind == kind && mediaIds.Contains(p.MediaId))
                                   .ToDictionaryAsync(p => p.MediaId);
            var newlyWatched = new List<int>();
            foreach (var id in mediaIds.Distinct())
            {
                if (!existing.TryGetValue(id, out var state))
                {
                    if (!watched) continue;   // no row already means unwatched
                    state = new PlaybackState { Kind = kind, MediaId = id };
                    db.PlaybackStates.Add(state);
                }
                if (watched && !state.IsWatched) newlyWatched.Add(id);
                PlaybackRules.SetWatched(state, watched);
            }
            if (newlyWatched.Count > 0) await LeaveFlightQueueAsync(db, kind, newlyWatched);
            await db.SaveChangesAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public Task SaveTrackPrefsAsync(MediaKind kind, int mediaId, int? audioTrackId, int? subtitleTrackId,
                                    string? externalSubtitlePath, long subtitleDelayMs) =>
        UpdateAsync(kind, mediaId, s =>
        {
            s.AudioTrackId = audioTrackId;
            s.SubtitleTrackId = subtitleTrackId;
            s.ExternalSubtitlePath = externalSubtitlePath;
            s.SubtitleDelayMs = subtitleDelayMs;
        });

    public async Task SetSeriesIntroAsync(int seriesId, long? startMs, long? endMs)
    {
        if (endMs is null) startMs = null;   // a start without an end means nothing; store "not set"
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Series.Where(s => s.Id == seriesId)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.IntroStartMs, startMs).SetProperty(s => s.IntroEndMs, endMs));
    }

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
            // Only the moment it becomes watched: something already watched and queued again for a rewatch stays
            var wasWatched = state.IsWatched;
            change(state);
            if (state.IsWatched && !wasWatched) await LeaveFlightQueueAsync(db, kind, [mediaId]);
            await db.SaveChangesAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Finished items drop out of the Flight Queue, in the same save that marks them watched.</summary>
    private static async Task LeaveFlightQueueAsync(LayoverDbContext db, MediaKind kind, IReadOnlyCollection<int> mediaIds)
    {
        var itemKind = kind == MediaKind.Movie ? LibraryItemKind.Movie : LibraryItemKind.Episode;
        var queued = await db.CollectionItems
            .Where(i => i.Kind == itemKind && mediaIds.Contains(i.MediaId) && db.Collections.Any(c => c.Id == i.CollectionId && c.IsFlightQueue))
            .ToListAsync();
        db.CollectionItems.RemoveRange(queued);
    }
}
