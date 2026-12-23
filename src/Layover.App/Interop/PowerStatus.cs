using System.Runtime.InteropServices;

namespace Layover.App.Interop;

/// <summary>Whether the laptop is on mains power, so heavy background work can wait for the charger.</summary>
internal static class PowerStatus
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;   // 0 battery, 1 mains, 255 unknown
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    /// <summary>True on mains power, and on desktops or when Windows can't tell.</summary>
    public static bool IsPluggedIn() => !GetSystemPowerStatus(out var s) || s.ACLineStatus != 0;
}
