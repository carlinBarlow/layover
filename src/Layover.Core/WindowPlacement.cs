namespace Layover.Core;

/// <summary>A rectangle in screen units.</summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>Where to reopen the main window, given where it was and the screens there are now.</summary>
public static class WindowPlacement
{
    /// <summary>How much of the title bar must be on a screen to count as "on that screen".</summary>
    private const double TitleBarHeight = 32, MinVisibleWidth = 120;

    /// <summary>
    /// The saved bounds, moved and shrunk to fit fully inside the screen that holds its title bar.
    /// Null when the title bar is on no screen (the monitor was unplugged), so the window opens centred instead.
    /// </summary>
    /// <param name="workAreas">Each screen's area without the taskbar.</param>
    public static ScreenRect? Restore(ScreenRect saved, IReadOnlyList<ScreenRect> workAreas, double minWidth, double minHeight)
    {
        var titleBar = new ScreenRect(saved.Left, saved.Top, saved.Width, TitleBarHeight);
        var screen = workAreas.Where(a => Overlap(titleBar, a) is { Width: >= MinVisibleWidth, Height: > 0 })
                              .OrderByDescending(a => Overlap(titleBar, a).Width)
                              .Cast<ScreenRect?>()
                              .FirstOrDefault();
        if (screen is not { } area) return null;

        var width = Math.Clamp(saved.Width, Math.Min(minWidth, area.Width), area.Width);
        var height = Math.Clamp(saved.Height, Math.Min(minHeight, area.Height), area.Height);
        var left = Math.Clamp(saved.Left, area.Left, area.Right - width);
        var top = Math.Clamp(saved.Top, area.Top, area.Bottom - height);
        return new ScreenRect(left, top, width, height);
    }

    private static ScreenRect Overlap(ScreenRect a, ScreenRect b)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        return new ScreenRect(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
    }
}
