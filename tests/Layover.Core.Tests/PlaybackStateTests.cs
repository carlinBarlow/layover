using Layover.Core.Models;

namespace Layover.Core.Tests;

public class PlaybackStateTests
{
    [Theory]
    [InlineData(0, 0, 0.0)]               // never played
    [InlineData(30_000, 120_000, 0.25)]
    [InlineData(120_000, 120_000, 1.0)]
    [InlineData(150_000, 120_000, 1.0)]   // clamped
    public void Progress_is_position_over_duration(long position, long duration, double expected)
    {
        var state = new PlaybackState { PositionMs = position, DurationMs = duration };
        Assert.Equal(expected, state.Progress, precision: 6);
    }
}
