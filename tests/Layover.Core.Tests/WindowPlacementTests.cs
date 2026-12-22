using Layover.Core;

namespace Layover.Core.Tests;

public class WindowPlacementTests
{
    private static readonly ScreenRect Main = new(0, 0, 1920, 1040);         // 1080p minus the taskbar
    private static readonly ScreenRect Right = new(1920, 0, 2560, 1400);     // a second screen to the right
    private const double MinW = 960, MinH = 600;

    [Fact]
    public void Window_fully_on_screen_is_left_alone()
    {
        var saved = new ScreenRect(100, 80, 1280, 800);
        Assert.Equal(saved, WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Window_on_the_second_screen_stays_there()
    {
        var saved = new ScreenRect(2200, 200, 1280, 800);
        Assert.Equal(saved, WindowPlacement.Restore(saved, [Main, Right], MinW, MinH));
    }

    [Fact]
    public void Screen_that_was_unplugged_means_open_centred()
    {
        var saved = new ScreenRect(2200, 200, 1280, 800);
        Assert.Null(WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Title_bar_barely_on_screen_does_not_count()
    {
        var saved = new ScreenRect(1850, 100, 1280, 800);   // only 70 px of the title bar on the main screen
        Assert.Null(WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Title_bar_above_the_screen_means_open_centred()
    {
        var saved = new ScreenRect(100, -200, 1280, 800);
        Assert.Null(WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Window_hanging_off_an_edge_is_pulled_back_inside()
    {
        var saved = new ScreenRect(1200, 600, 1280, 800);
        Assert.Equal(new ScreenRect(640, 240, 1280, 800), WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Window_bigger_than_the_screen_is_shrunk_to_fit()
    {
        var saved = new ScreenRect(10, 10, 2500, 1400);
        Assert.Equal(Main, WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Window_smaller_than_the_minimum_grows()
    {
        var saved = new ScreenRect(100, 100, 400, 300);
        Assert.Equal(new ScreenRect(100, 100, MinW, MinH), WindowPlacement.Restore(saved, [Main], MinW, MinH));
    }

    [Fact]
    public void Screen_smaller_than_the_minimum_wins_over_the_minimum()
    {
        var tiny = new ScreenRect(0, 0, 800, 560);
        var saved = new ScreenRect(0, 0, 1280, 800);
        Assert.Equal(tiny, WindowPlacement.Restore(saved, [tiny], MinW, MinH));
    }

    [Fact]
    public void Window_spanning_two_screens_goes_to_the_one_with_more_title_bar()
    {
        var saved = new ScreenRect(1500, 100, 1280, 800);   // 420 px on Main, 860 px on Right
        Assert.Equal(new ScreenRect(1920, 100, 1280, 800), WindowPlacement.Restore(saved, [Main, Right], MinW, MinH));
    }

    [Fact]
    public void Screen_left_of_the_main_one_with_negative_coordinates_works()
    {
        var left = new ScreenRect(-1920, 0, 1920, 1040);
        var saved = new ScreenRect(-1500, 100, 1280, 800);
        Assert.Equal(saved, WindowPlacement.Restore(saved, [Main, left], MinW, MinH));
    }
}
