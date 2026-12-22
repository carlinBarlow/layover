using System.Runtime.InteropServices;
using Layover.Core;

namespace Layover.App.Interop;

/// <summary>The work area (screen minus taskbar) of every monitor.</summary>
internal static class Monitors
{
    /// <param name="dipsPerPixel">1 / DPI scale, to convert device pixels to WPF units.</param>
    public static List<ScreenRect> WorkAreas(double dipsPerPixel)
    {
        var areas = new List<ScreenRect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var r = info.Work;
                areas.Add(new ScreenRect(r.Left * dipsPerPixel, r.Top * dipsPerPixel,
                                         (r.Right - r.Left) * dipsPerPixel, (r.Bottom - r.Top) * dipsPerPixel));
            }
            return true;
        }, IntPtr.Zero);
        return areas;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
