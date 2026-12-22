using System.Runtime.InteropServices;

namespace Layover.App.Interop;

/// <summary>Keeps the screen on and the PC awake while a video plays, so the display never dims mid film.</summary>
internal static class SleepBlocker
{
    [Flags]
    private enum ExecutionState : uint
    {
        SystemRequired = 0x00000001,
        DisplayRequired = 0x00000002,
        Continuous = 0x80000000,
    }

    [DllImport("kernel32.dll")]
    private static extern ExecutionState SetThreadExecutionState(ExecutionState flags);

    // The request belongs to the calling thread, so always call both from the UI thread
    public static void KeepAwake() =>
        SetThreadExecutionState(ExecutionState.Continuous | ExecutionState.DisplayRequired | ExecutionState.SystemRequired);

    public static void AllowSleep() => SetThreadExecutionState(ExecutionState.Continuous);
}
