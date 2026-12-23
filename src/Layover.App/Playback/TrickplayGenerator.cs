using System.IO;   // WPF projects leave System.IO out of implicit usings
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Playback;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Layover.App.Playback;

/// <summary>
/// Makes one title's seek bar previews. A hidden, silent player decodes into memory at 320 px wide; it pauses on
/// the first frame, then seeks to each frame time (a seek while paused delivers that one frame), copying each
/// into a sheet. Seeks are exact rather than to the nearest keyframe, which can be 10 seconds away and would
/// repeat the same picture across several tiles. Blocking: call it from a background thread.
/// </summary>
public sealed class TrickplayGenerator(Lazy<LibVLC> libVlc, TrickplayStore store, ILogger<TrickplayGenerator> log)
{
    private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(4);

    /// <summary>Makes and saves the previews. False when it was cancelled or the file couldn't be read.</summary>
    public bool Generate(MediaFileInfo file, CancellationToken ct)
    {
        var temp = store.BeginWrite(file.Kind, file.Id);
        try
        {
            // Now and then a whole pass comes back blank (a LibVLC quirk with paused seeking); a fresh player
            // nearly always gets it on the second go
            var manifest = Grab(file, temp, ct, out var blank);
            if (manifest is null && blank) manifest = Grab(file, temp, ct, out _);
            if (manifest is null) { store.Abandon(temp); return false; }
            store.Commit(file.Kind, file.Id, temp, manifest);
            return true;
        }
        catch (Exception ex)
        {
            store.Abandon(temp);
            if (ex is OperationCanceledException) return false;
            log.LogWarning(ex, "Making seek previews for {Path} failed", file.FilePath);
            return false;
        }
    }

    private TrickplayManifest? Grab(MediaFileInfo file, string folder, CancellationToken ct, out bool cameOutBlank)
    {
        cameOutBlank = false;
        using var frame = new AutoResetEvent(false);
        var tileH = 0;
        var buffer = IntPtr.Zero;
        const int tileW = Trickplay.TileWidth;
        const int bytesPerPixel = 4;

        using var media = new Media(libVlc.Value, file.FilePath, FromType.FromPath);
        // The clock stands still while paused, so every frame looks late: without these, the decoder sometimes
        // "hurries" by skipping work and hands back blank frames for the whole file
        foreach (var option in new[] { ":no-audio", ":no-spu", ":avcodec-hw=none", ":avcodec-threads=2",
                                       ":avcodec-hurry-up=0", ":avcodec-skip-frame=0", ":avcodec-skip-idct=0",
                                       ":no-drop-late-frames", ":no-skip-frames" })
            media.AddOption(option);
        using var player = new MediaPlayer(libVlc.Value) { EnableHardwareDecoding = false, EnableKeyInput = false, EnableMouseInput = false };

        // Asked once per video format; files whose frame size changes midway ask again, and keep the first size
        player.SetVideoFormatCallbacks((ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines) =>
        {
            log.LogDebug("Seek previews: video format {Width}x{Height} for {Path}", width, height, file.FilePath);
            if (tileH == 0)
            {
                tileH = Trickplay.TileHeightFor((int)width, (int)height);
                buffer = Marshal.AllocHGlobal(tileW * bytesPerPixel * tileH);
            }
            Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
            width = tileW;
            height = (uint)tileH;
            pitches = tileW * bytesPerPixel;
            lines = (uint)tileH;
            return 1;
        }, (ref IntPtr opaque) => { });
        var locks = 0;
        player.SetVideoCallbacks((opaque, planes) => { Interlocked.Increment(ref locks); Marshal.WriteIntPtr(planes, buffer); return IntPtr.Zero; },
                                 null,
                                 (opaque, picture) => frame.Set());

        try
        {
            player.Play(media);
            if (!Wait(frame, FirstFrameTimeout, ct)) { log.LogInformation("No video frames from {Path}; no seek previews", file.FilePath); return null; }
            player.SetPause(true);

            var length = player.Length;
            for (var i = 0; length <= 0 && i < 20; i++) { Thread.Sleep(100); length = player.Length; }
            if (length <= 0) return null;

            var interval = Trickplay.IntervalFor(length);
            var times = Trickplay.FrameTimes(length, interval);
            var stride = tileW * bytesPerPixel * Trickplay.Columns;
            var sheetBytes = new byte[stride * tileH * Trickplay.Rows];
            var tilesPerSheet = Trickplay.Columns * Trickplay.Rows;
            var missed = 0;
            var blank = 0;

            for (var i = 0; i < times.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                frame.Reset();
                player.Time = times[i];
                if (!Wait(frame, FrameTimeout, ct)) missed++;   // keeps the previous frame rather than a gap
                frame.WaitOne(20);   // a second frame sometimes follows the seek; take the later one
                if (IsBlank(buffer, tileW * tileH)) blank++;

                var within = i % tilesPerSheet;
                var x = within % Trickplay.Columns * tileW * bytesPerPixel;
                var y = within / Trickplay.Columns * tileH;
                for (var row = 0; row < tileH; row++)
                    Marshal.Copy(buffer + row * tileW * bytesPerPixel, sheetBytes, (y + row) * stride + x, tileW * bytesPerPixel);

                if (within == tilesPerSheet - 1 || i == times.Count - 1)
                {
                    var rowsUsed = within / Trickplay.Columns + 1;
                    SaveSheet(Path.Combine(folder, TrickplayManifest.SheetName(i / tilesPerSheet)), sheetBytes, stride, tileW * Trickplay.Columns, rowsUsed * tileH);
                    Array.Clear(sheetBytes);
                }
            }

            log.LogDebug("Seek previews: {Locks} frames decoded for {Count} tiles, {Blank} blank", locks, times.Count, blank);
            if (missed > times.Count / 4) { log.LogInformation("Too many frames missing from {Path}; no seek previews", file.FilePath); return null; }
            // A film has dark scenes, but not wall to wall: mostly blank means decoding went wrong, so try again later
            if (blank > times.Count * 3 / 4)
            {
                log.LogInformation("Seek previews for {Path} came out blank", file.FilePath);
                cameOutBlank = true;
                return null;
            }
            log.LogInformation("Made {Count} seek previews for {Path}", times.Count, file.FilePath);
            return new TrickplayManifest(TrickplayManifest.CurrentVersion, file.FileSize, file.FileModifiedUtc, length, interval,
                                         tileW, tileH, Trickplay.Columns, Trickplay.Rows, times.Count);
        }
        finally
        {
            player.Stop();   // waits for VLC's threads; nothing here needs the UI thread
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Every sampled pixel close to black.</summary>
    private static bool IsBlank(IntPtr pixels, int count)
    {
        for (var i = 0; i < count; i += 97)   // a spread of pixels is plenty
        {
            var bgr = Marshal.ReadInt32(pixels, i * 4) & 0xFFFFFF;
            if ((bgr & 0xFF) > 12 || (bgr >> 8 & 0xFF) > 12 || (bgr >> 16) > 12) return false;
        }
        return true;
    }

    private static bool Wait(WaitHandle handle, TimeSpan timeout, CancellationToken ct) =>
        WaitHandle.WaitAny([handle, ct.WaitHandle], timeout) switch
        {
            0 => true,
            1 => throw new OperationCanceledException(ct),
            _ => false,
        };

    private static void SaveSheet(string path, byte[] pixels, int stride, int width, int height)
    {
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        var encoder = new JpegBitmapEncoder { QualityLevel = 70 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
