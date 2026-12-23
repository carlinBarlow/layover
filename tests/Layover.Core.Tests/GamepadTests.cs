namespace Layover.Core.Tests;

public class GamepadTests
{
    private readonly GamepadInput _pad = new();
    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private IReadOnlyList<PadButton> At(int ms, ushort buttons = 0, byte lt = 0, byte rt = 0, short x = 0, short y = 0) =>
        _pad.Update(new PadState(buttons, lt, rt, x, y), Ms(ms));

    [Fact]
    public void A_button_counts_once_per_press()
    {
        Assert.Equal([PadButton.A], At(0, PadState.ABit));
        Assert.Empty(At(16, PadState.ABit));
        Assert.Empty(At(2000, PadState.ABit));      // buttons other than directions never repeat
        Assert.Empty(At(2016));
        Assert.Equal([PadButton.A], At(2032, PadState.ABit));
    }

    [Fact]
    public void Several_buttons_pressed_together_all_count()
    {
        var presses = At(0, PadState.ABit | PadState.LeftShoulderBit | PadState.StartBit);
        Assert.Equal([PadButton.A, PadButton.LeftShoulder, PadButton.Start], presses);
    }

    [Fact]
    public void Held_direction_repeats_after_a_delay()
    {
        Assert.Equal([PadButton.Down], At(0, PadState.DPadDown));
        Assert.Empty(At(400, PadState.DPadDown));
        Assert.Equal([PadButton.Down], At(450, PadState.DPadDown));
        Assert.Empty(At(500, PadState.DPadDown));
        Assert.Equal([PadButton.Down], At(570, PadState.DPadDown));
        Assert.Empty(At(600));                        // let go: no more repeats
        Assert.Empty(At(2000));
    }

    [Fact]
    public void Only_the_newest_direction_repeats()
    {
        At(0, PadState.DPadDown);
        Assert.Equal([PadButton.Right], At(100, PadState.DPadDown | PadState.DPadRight));
        Assert.Equal([PadButton.Right], At(550, PadState.DPadDown | PadState.DPadRight));
        Assert.Empty(At(600, PadState.DPadDown));     // the right went up; down was not the repeating one
        Assert.Empty(At(1500, PadState.DPadDown));
    }

    [Fact]
    public void Stick_acts_as_directions_with_a_dead_zone()
    {
        Assert.Empty(At(0, x: 8000, y: -5000));       // resting drift
        Assert.Equal([PadButton.Right], At(16, x: 30000, y: 4000));
        Assert.Empty(At(32, x: 12000));               // eased back, still above release
        Assert.Empty(At(48, x: 4000));                // released
        Assert.Equal([PadButton.Up], At(64, y: 30000));     // XInput's Y points up
        Assert.Empty(At(80));
        Assert.Equal([PadButton.Down], At(96, y: -30000));
        Assert.Empty(At(112));
        Assert.Equal([PadButton.Left], At(128, x: short.MinValue));
    }

    [Theory]
    [InlineData(20000, 3000, PadButton.Right)]
    [InlineData(-20000, 3000, PadButton.Left)]
    [InlineData(3000, 20000, PadButton.Up)]
    [InlineData(3000, -20000, PadButton.Down)]
    [InlineData(20000, 19000, PadButton.Right)]       // diagonal: the stronger axis wins
    [InlineData(10000, 10000, null)]
    public void Stick_direction_follows_the_stronger_axis(short x, short y, PadButton? expected) =>
        Assert.Equal(expected, GamepadInput.StickDirection(x, y, null));

    [Fact]
    public void Stick_turning_to_another_direction_switches_once_the_new_axis_wins()
    {
        Assert.Equal(PadButton.Right, GamepadInput.StickDirection(12000, 11000, PadButton.Right));
        Assert.Equal(PadButton.Up, GamepadInput.StickDirection(12000, 20000, PadButton.Right));
    }

    [Fact]
    public void Stick_held_repeats_like_the_d_pad()
    {
        At(0, y: -30000);
        Assert.Equal([PadButton.Down], At(460, y: -30000));
    }

    [Fact]
    public void Triggers_press_firmly_and_release_late()
    {
        Assert.Empty(At(0, lt: 100));
        Assert.Equal([PadButton.LeftTrigger], At(16, lt: 200));
        Assert.Empty(At(32, lt: 90));                 // still held
        Assert.Empty(At(48, lt: 30));                 // released
        Assert.Equal([PadButton.LeftTrigger, PadButton.RightTrigger], At(64, lt: 255, rt: 255));
        Assert.Empty(At(2000, lt: 255, rt: 255));     // triggers don't repeat
    }

    [Fact]
    public void Reset_forgets_held_buttons()
    {
        At(0, PadState.ABit | PadState.DPadUp);
        _pad.Reset();
        Assert.Equal([PadButton.A, PadButton.Up], At(16, PadState.ABit | PadState.DPadUp));
    }
}
