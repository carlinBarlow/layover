using System.Runtime.InteropServices;

namespace Layover.App.Interop;

/// <summary>
/// Presses keys as if typed, for controller input in the library. Going through real keyboard input means
/// WPF's own focus movement, focus rings, menus and shortcuts all behave exactly as they do from the keyboard.
/// Only used while one of Layover's windows is in front.
/// </summary>
internal static class KeyInjector
{
    public const ushort Back = 0x08, Return = 0x0D, Shift = 0x10, Escape = 0x1B, Space = 0x20,
                        Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, F10 = 0x79;

    /// <summary>True when the window in front belongs to this app.</summary>
    public static bool AppIsInFront()
    {
        var front = GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        GetWindowThreadProcessId(front, out var pid);
        return pid == Environment.ProcessId;
    }

    /// <summary>Presses and releases a key, holding Shift if asked.</summary>
    public static void Press(ushort key, bool shift = false)
    {
        if (!AppIsInFront()) return;
        var inputs = new List<Input>();
        if (shift) inputs.Add(Key(Shift, up: false));
        inputs.Add(Key(key, up: false));
        inputs.Add(Key(key, up: true));
        if (shift) inputs.Add(Key(Shift, up: true));
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>());
    }

    private static Input Key(ushort vk, bool up)
    {
        const uint KeyUp = 0x0002, Extended = 0x0001;
        var extended = vk is Left or Up or Right or Down;
        return new Input
        {
            Type = 1,   // keyboard
            Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = vk, Flags = (up ? KeyUp : 0) | (extended ? Extended : 0) } },
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    // Sized for the largest member (mouse input) so the struct matches what SendInput expects
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, ScanCode;
        public uint Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
