using System.Runtime.InteropServices;
using Layover.Core;

namespace Layover.App.Interop;

/// <summary>Reads Xbox style controllers through XInput, which is built into Windows 10 and 11.</summary>
internal static class XInput
{
    public const int MaxControllers = 4;
    private static bool _missing;   // no XInput on this machine; stop trying

    /// <summary>The controller's state, or null when nothing is plugged in at that slot.</summary>
    public static PadState? Read(int slot)
    {
        if (_missing) return null;
        try
        {
            if (XInputGetState((uint)slot, out var state) != 0) return null;
            var g = state.Gamepad;
            return new PadState(g.Buttons, g.LeftTrigger, g.RightTrigger, g.ThumbLX, g.ThumbLY);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _missing = true;
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint PacketNumber;
        public Gamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out State state);
}
