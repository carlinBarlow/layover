namespace Layover.Core.Tests;

public class MiniPlayerTests
{
    private static readonly ScreenRect Left = new(-1920, 0, 1920, 1032), Right = new(0, 0, 2560, 1400);
    private static readonly ScreenRect[] Screens = [Left, Right];

    [Fact]
    public void First_time_goes_to_the_bottom_right_of_the_players_screen()
    {
        Assert.Equal(new ScreenRect(-24 - 480, 1032 - 24 - 270, 480, 270), MiniPlayer.Place(null, Screens, -960, 500));
        Assert.Equal(new ScreenRect(2560 - 24 - 480, 1400 - 24 - 270, 480, 270), MiniPlayer.Place(null, Screens, 1000, 500));
    }

    [Fact]
    public void Saved_bounds_are_reused_when_on_a_screen()
    {
        var saved = new ScreenRect(100, 100, 640, 360);
        Assert.Equal(saved, MiniPlayer.Place(saved, Screens, -960, 500));
    }

    [Fact]
    public void Saved_bounds_on_an_unplugged_screen_fall_back_to_the_corner()
    {
        var saved = new ScreenRect(5000, 100, 640, 360);
        Assert.Equal(new ScreenRect(2560 - 24 - 480, 1400 - 24 - 270, 480, 270), MiniPlayer.Place(saved, Screens, 1000, 500));
    }

    [Fact]
    public void Too_small_saved_bounds_grow_to_the_minimum()
    {
        var fit = MiniPlayer.Place(new ScreenRect(100, 100, 200, 20), Screens, 0, 0);
        Assert.Equal((320, 180), (fit.Width, fit.Height));
    }

    [Fact]
    public void Point_off_every_screen_uses_the_nearest()
    {
        Assert.Equal(Right, MiniPlayer.ScreenAt(Screens, 9000, 300));
        Assert.Equal(Left, MiniPlayer.ScreenAt(Screens, -5000, 300));
    }

    [Fact]
    public void Centre_fits_the_window_on_its_screen()
    {
        Assert.Equal(new ScreenRect(-1920 + 320, 156, 1280, 720), MiniPlayer.Centre(Screens, -100, 100, 1280, 720));
        Assert.Equal(new ScreenRect(-1920, 0, 1920, 1032), MiniPlayer.Centre(Screens, -100, 100, 4000, 3000));
    }

    [Fact]
    public void No_screens_still_gives_a_place() =>
        Assert.Equal(480, MiniPlayer.Place(null, [], 0, 0).Width);
}
