using Layover.Core;
using Layover.Core.Services;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;

namespace Layover.App.Playback;

/// <summary>Reads a file's video and audio streams with LibVLC's parser (local only, no network lookups).</summary>
public sealed class LibVlcMediaProbe(Lazy<LibVLC> libVlc, ILogger<LibVlcMediaProbe> log) : IMediaProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public Task<MediaTechInfo?> ProbeAsync(string path, CancellationToken ct = default) => Task.Run(async () =>
    {
        using var media = new Media(libVlc.Value, path, FromType.FromPath);

        // Wait for ParsedChanged through our own task rather than awaiting media.Parse(). That helper resumes
        // on LibVLC's event thread, and disposing a Media from inside a LibVLC callback crashes the process.
        // RunContinuationsAsynchronously moves the rest of this method off that thread.
        var parsed = new TaskCompletionSource<MediaParsedStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnParsed(object? sender, MediaParsedChangedEventArgs e) => parsed.TrySetResult(e.ParsedStatus);
        media.ParsedChanged += OnParsed;
        try
        {
            _ = media.Parse(MediaParseOptions.ParseLocal, (int)Timeout.TotalMilliseconds);   // result comes through OnParsed
            var status = await parsed.Task.WaitAsync(Timeout + TimeSpan.FromSeconds(1), ct);
            if (status != MediaParsedStatus.Done)
            {
                log.LogDebug("Parsing {Path} ended with {Status}", path, status);
                return null;
            }
            return Describe(media.Tracks);
        }
        catch (TimeoutException)
        {
            log.LogDebug("Parsing {Path} timed out", path);
            media.ParseStop();
            return null;
        }
        finally
        {
            media.ParsedChanged -= OnParsed;
        }
    }, ct);

    /// <summary>The first video and first audio stream, as "1080p HEVC" and "AC3 5.1", plus every track's language.</summary>
    internal static MediaTechInfo Describe(IEnumerable<MediaTrack> tracks)
    {
        string? video = null, audio = null;
        var audioLanguages = new List<string?>();
        var subtitleLanguages = new List<string?>();
        foreach (var t in tracks)
        {
            if (t.TrackType == TrackType.Video && video is null)
                video = MediaFormat.VideoLabel((int)t.Data.Video.Width, (int)t.Data.Video.Height, MediaFormat.FourCC(t.Codec));
            else if (t.TrackType == TrackType.Audio)
            {
                audio ??= MediaFormat.AudioLabel(MediaFormat.FourCC(t.Codec), (int)t.Data.Audio.Channels);
                audioLanguages.Add(string.IsNullOrWhiteSpace(t.Language) ? null : t.Language);
            }
            else if (t.TrackType == TrackType.Text)
                subtitleLanguages.Add(string.IsNullOrWhiteSpace(t.Language) ? null : t.Language);
        }
        return new MediaTechInfo(video, audio, audioLanguages, subtitleLanguages);
    }
}
