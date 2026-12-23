namespace Layover.Core.Tests;

public sealed class TrickplayTests
{
    private static TrickplayManifest Manifest(int count = 445, long interval = 2000) =>
        new(TrickplayManifest.CurrentVersion, 100, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), count * interval, interval,
            320, 136, 10, 10, count);

    [Theory]
    [InlineData(888_032, 2_000)]       // Sintel, 15 minutes: the 2 s floor
    [InlineData(1_800_000, 6_000)]     // 30 minutes: about 300 frames
    [InlineData(3_000_000, 10_000)]
    [InlineData(7_200_000, 10_000)]    // 2 hours: the 10 s cap
    [InlineData(60_000, 2_000)]
    public void Interval_aims_for_about_300_frames_within_limits(long length, long interval) =>
        Assert.Equal(interval, Trickplay.IntervalFor(length));

    [Fact]
    public void Frame_times_cover_the_whole_file()
    {
        Assert.Equal([0L, 2000, 4000], Trickplay.FrameTimes(5000, 2000));
        Assert.Equal([0L, 2000], Trickplay.FrameTimes(4000, 2000));
        Assert.Empty(Trickplay.FrameTimes(0, 2000));
    }

    [Theory]
    [InlineData(1280, 544, 136)]
    [InlineData(1920, 1080, 180)]
    [InlineData(720, 576, 256)]
    [InlineData(0, 0, 180)]       // unknown: 16:9
    public void Tiles_keep_the_shape_and_an_even_height(int w, int h, int tileH) =>
        Assert.Equal(tileH, Trickplay.TileHeightFor(w, h));

    [Fact]
    public void Tiles_are_found_row_by_row_across_sheets()
    {
        var m = Manifest();
        Assert.Equal(new TrickplayTile(0, 0, 0, 320, 136), Trickplay.TileAt(m, 0));
        Assert.Equal(new TrickplayTile(0, 3 * 320, 1 * 136, 320, 136), Trickplay.TileAt(m, 13 * 2000 + 1999));
        Assert.Equal(new TrickplayTile(1, 0, 0, 320, 136), Trickplay.TileAt(m, 100 * 2000));
        Assert.Equal(new TrickplayTile(4, 4 * 320, 4 * 136, 320, 136), Trickplay.TileAt(m, 10_000_000));   // past the end: the last
        Assert.Equal(5, m.SheetCount);
    }

    [Fact]
    public void No_tiles_no_preview() => Assert.Null(Trickplay.TileAt(Manifest(count: 0), 0));

    [Fact]
    public void A_replaced_file_or_old_format_no_longer_matches()
    {
        var m = Manifest();
        var date = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(m.Matches(100, date.AddSeconds(1)));
        Assert.False(m.Matches(101, date));
        Assert.False(m.Matches(100, date.AddMinutes(1)));
        Assert.False((m with { Version = 0 }).Matches(100, date));
    }
}
