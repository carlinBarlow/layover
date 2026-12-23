namespace Layover.Core;

/// <summary>A controller button, with the stick folded into the directions and the triggers as buttons.</summary>
public enum PadButton
{
    A, B, X, Y, Up, Down, Left, Right, LeftShoulder, RightShoulder, LeftTrigger, RightTrigger, Start, Back,
}

/// <summary>One reading of an XInput controller: the button bits, the triggers (0 to 255) and the left stick.</summary>
public readonly record struct PadState(ushort Buttons, byte LeftTrigger = 0, byte RightTrigger = 0, short LeftX = 0, short LeftY = 0)
{
    // XInput's button bits
    public const ushort DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008,
                        StartBit = 0x0010, BackBit = 0x0020, LeftShoulderBit = 0x0100, RightShoulderBit = 0x0200,
                        ABit = 0x1000, BBit = 0x2000, XBit = 0x4000, YBit = 0x8000;
}

/// <summary>
/// Turns controller readings into presses. A button counts once when it goes down; a held direction (D-pad or
/// stick) repeats like a held arrow key, so you can scroll through a long list. The stick and triggers need a
/// firm push to press and must come most of the way back to release, so a resting stick never drifts.
/// </summary>
public sealed class GamepadInput
{
    public const short StickPress = 16000, StickRelease = 9000;
    public const byte TriggerPress = 130, TriggerRelease = 60;
    public static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(450), RepeatInterval = TimeSpan.FromMilliseconds(120);

    private static readonly (ushort Bit, PadButton Button)[] Bits =
    [
        (PadState.ABit, PadButton.A), (PadState.BBit, PadButton.B), (PadState.XBit, PadButton.X), (PadState.YBit, PadButton.Y),
        (PadState.DPadUp, PadButton.Up), (PadState.DPadDown, PadButton.Down),
        (PadState.DPadLeft, PadButton.Left), (PadState.DPadRight, PadButton.Right),
        (PadState.LeftShoulderBit, PadButton.LeftShoulder), (PadState.RightShoulderBit, PadButton.RightShoulder),
        (PadState.StartBit, PadButton.Start), (PadState.BackBit, PadButton.Back),
    ];

    private static readonly PadButton[] AllButtons = Enum.GetValues<PadButton>();

    private static bool IsDirection(PadButton b) => b is PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right;

    private readonly HashSet<PadButton> _held = [];
    private PadButton? _stick;            // the direction the stick is pushed, if any
    private PadButton? _repeating;        // the direction that repeats while held
    private TimeSpan _nextRepeat;

    /// <summary>The presses since the last reading, in a fixed order.</summary>
    public IReadOnlyList<PadButton> Update(PadState state, TimeSpan now)
    {
        var down = new HashSet<PadButton>();
        foreach (var (bit, button) in Bits)
            if ((state.Buttons & bit) != 0) down.Add(button);

        if (Pressed(state.LeftTrigger, _held.Contains(PadButton.LeftTrigger))) down.Add(PadButton.LeftTrigger);
        if (Pressed(state.RightTrigger, _held.Contains(PadButton.RightTrigger))) down.Add(PadButton.RightTrigger);

        _stick = StickDirection(state.LeftX, state.LeftY, _stick);
        if (_stick is { } s) down.Add(s);

        var presses = new List<PadButton>();
        foreach (var button in AllButtons)
        {
            if (!down.Contains(button) || _held.Contains(button)) continue;
            presses.Add(button);
            if (IsDirection(button))
            {
                _repeating = button;
                _nextRepeat = now + RepeatDelay;
            }
        }

        // Only the newest direction repeats, and only while it's still held
        if (_repeating is { } r && !down.Contains(r)) _repeating = null;
        if (_repeating is { } rep && !presses.Contains(rep) && now >= _nextRepeat)
        {
            presses.Add(rep);
            _nextRepeat = now + RepeatInterval;
        }

        _held.Clear();
        _held.UnionWith(down);
        return presses;
    }

    /// <summary>Forget what's held, e.g. when the controller is unplugged, so nothing repeats on its own.</summary>
    public void Reset()
    {
        _held.Clear();
        _stick = _repeating = null;
    }

    private static bool Pressed(byte value, bool wasHeld) => value >= (wasHeld ? TriggerRelease : TriggerPress);

    /// <summary>The stick's direction along its stronger axis. Once pushed, it stays pushed until it comes back
    /// under the release threshold, so wobble near the edge doesn't press again.</summary>
    public static PadButton? StickDirection(short x, short y, PadButton? current)
    {
        int ax = Math.Abs((int)x), ay = Math.Abs((int)y);
        if (current is { } c)
        {
            var along = c switch
            {
                PadButton.Left => -x, PadButton.Right => x, PadButton.Up => y, _ => -y,   // XInput's Y points up
            };
            var across = c is PadButton.Left or PadButton.Right ? ay : ax;
            if (along >= StickRelease && along >= across) return c;
        }
        if (Math.Max(ax, ay) < StickPress) return null;
        return ax >= ay ? (x < 0 ? PadButton.Left : PadButton.Right) : (y > 0 ? PadButton.Up : PadButton.Down);
    }
}
