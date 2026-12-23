using System.Text.Json.Serialization;

namespace Layover.Core;

/// <summary>
/// Describes one title's seek bar previews: small frames every <see cref="IntervalMs"/>, packed row by row into
/// JPEG sheets of <see cref="Columns"/> x <see cref="Rows"/> tiles named sheet-000.jpg, sheet-001.jpg and so on.
/// The file's size and date are kept so previews are made again when the file is replaced.
/// </summary>
public sealed record TrickplayManifest(
    int Version, long FileSize, DateTime FileModifiedUtc, long LengthMs, long IntervalMs,
    int TileWidth, int TileHeight, int Columns, int Rows, int Count)
{
    public const int CurrentVersion = 1;

    [JsonIgnore] public int TilesPerSheet => Columns * Rows;
    [JsonIgnore] public int SheetCount => (Count + TilesPerSheet - 1) / TilesPerSheet;

    /// <summary>Still describes this file (same size and date, same format version).</summary>
    public bool Matches(long fileSize, DateTime fileModifiedUtc) =>
        Version == CurrentVersion && FileSize == fileSize && Math.Abs((FileModifiedUtc - fileModifiedUtc).TotalSeconds) < 2;

    public static string SheetName(int sheet) => $"sheet-{sheet:000}.jpg";
}

/// <summary>Where a preview tile sits: which sheet, and its pixel rectangle on it.</summary>
public readonly record struct TrickplayTile(int Sheet, int X, int Y, int Width, int Height);

public static class Trickplay
{
    public const int TileWidth = 320;
    public const int Columns = 10;
    public const int Rows = 10;

    /// <summary>Longest gap between frames; short files get closer ones, but never under 2 s apart.</summary>
    public const long MaxIntervalMs = 10_000;
    public const long MinIntervalMs = 2_000;

    /// <summary>About 300 frames for anything up to 50 minutes, then one every 10 seconds.</summary>
    public static long IntervalFor(long lengthMs) =>
        Math.Clamp(lengthMs / 300 / 1000 * 1000, MinIntervalMs, MaxIntervalMs);

    /// <summary>The frame times to grab: 0, interval, 2 x interval, … up to the end.</summary>
    public static IReadOnlyList<long> FrameTimes(long lengthMs, long intervalMs)
    {
        if (lengthMs <= 0 || intervalMs <= 0) return [];
        var count = (int)((lengthMs - 1) / intervalMs) + 1;
        return Enumerable.Range(0, count).Select(i => i * intervalMs).ToList();
    }

    /// <summary>Tile height for a frame of the given size, kept even (video formats like even sizes).</summary>
    public static int TileHeightFor(int sourceWidth, int sourceHeight, int tileWidth = TileWidth)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0) return tileWidth * 9 / 16 / 2 * 2;
        return Math.Max(2, (int)Math.Round(tileWidth * (double)sourceHeight / sourceWidth / 2) * 2);
    }

    /// <summary>The tile nearest before a position, or null when there are no previews.</summary>
    public static TrickplayTile? TileAt(TrickplayManifest m, long positionMs)
    {
        if (m.Count <= 0 || m.IntervalMs <= 0) return null;
        var index = (int)Math.Clamp(positionMs / m.IntervalMs, 0, m.Count - 1);
        var within = index % m.TilesPerSheet;
        return new TrickplayTile(index / m.TilesPerSheet,
                                 within % m.Columns * m.TileWidth, within / m.Columns * m.TileHeight,
                                 m.TileWidth, m.TileHeight);
    }
}
