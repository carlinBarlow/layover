namespace Layover.Core;

/// <summary>Where the mini player goes: where it was last time, or the bottom right corner of the screen.</summary>
public static class MiniPlayer
{
    public const double DefaultWidth = 480, DefaultHeight = 270, MinWidth = 320, MinHeight = 180;

    /// <summary>Gap between the mini player and the screen edges the first time.</summary>
    public const double EdgeGap = 24;

    /// <summary>
    /// The saved bounds if they still fit on a screen, otherwise the default size in the bottom right corner of
    /// the screen around <paramref name="nearX"/>, <paramref name="nearY"/> (where the player is now).
    /// </summary>
    public static ScreenRect Place(ScreenRect? saved, IReadOnlyList<ScreenRect> workAreas, double nearX, double nearY)
    {
        if (saved is { } s && WindowPlacement.Restore(s, workAreas, MinWidth, MinHeight) is { } fit) return fit;
        var area = ScreenAt(workAreas, nearX, nearY);
        var width = Math.Min(DefaultWidth, area.Width - 2 * EdgeGap);
        var height = Math.Min(DefaultHeight, area.Height - 2 * EdgeGap);
        return new ScreenRect(area.Right - width - EdgeGap, area.Bottom - height - EdgeGap, width, height);
    }

    /// <summary>A window of the given size centred on the screen around the point, shrunk to fit if needed.</summary>
    public static ScreenRect Centre(IReadOnlyList<ScreenRect> workAreas, double nearX, double nearY, double width, double height)
    {
        var area = ScreenAt(workAreas, nearX, nearY);
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        return new ScreenRect(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
    }

    /// <summary>The screen holding the point, or the nearest one.</summary>
    public static ScreenRect ScreenAt(IReadOnlyList<ScreenRect> workAreas, double x, double y)
    {
        if (workAreas.Count == 0) return new ScreenRect(0, 0, 1280, 720);
        return workAreas.OrderBy(a => Distance(a, x, y)).First();
    }

    private static double Distance(ScreenRect a, double x, double y)
    {
        var dx = Math.Max(0, Math.Max(a.Left - x, x - a.Right));
        var dy = Math.Max(0, Math.Max(a.Top - y, y - a.Bottom));
        return dx * dx + dy * dy;
    }
}
