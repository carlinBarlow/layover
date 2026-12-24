using Layover.Core;

namespace Layover.Core.Tests;

public class DisplayTextTests
{
    [Theory]
    [InlineData(1, 2, null, "S01E02")]
    [InlineData(1, 2, 3, "S01E02-E03")]
    [InlineData(1, 2, 2, "S01E02")]
    [InlineData(12, 105, null, "S12E105")]
    [InlineData(0, 1, null, "S00E01")]
    public void EpisodeCode(int season, int episode, int? end, string expected) =>
        Assert.Equal(expected, DisplayText.EpisodeCode(season, episode, end));

    [Theory]
    [InlineData(148, "2h 28m")]
    [InlineData(120, "2h")]
    [InlineData(48, "48m")]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void Runtime(int? minutes, string? expected) => Assert.Equal(expected, DisplayText.Runtime(minutes));

    [Theory]
    [InlineData(0, 4_320_000, "1h 12m left")]
    [InlineData(3_000_000, 3_300_000, "5m left")]
    [InlineData(3_290_000, 3_300_000, "Less than a minute left")]
    [InlineData(5_000_000, 3_300_000, "Less than a minute left")]   // position past the end
    public void TimeLeft(long position, long duration, string expected) =>
        Assert.Equal(expected, DisplayText.TimeLeft(position, duration));

    [Theory]
    [InlineData(4_354_000, "1:12:34")]
    [InlineData(754_000, "12:34")]
    [InlineData(5_000, "0:05")]
    [InlineData(-1, "0:00")]
    public void Clock(long ms, string expected) => Assert.Equal(expected, DisplayText.Clock(ms));

    [Theory]
    [InlineData("1:30", 90_000)]
    [InlineData(" 0:05 ", 5_000)]
    [InlineData("12:34", 754_000)]
    [InlineData("1:02:03", 3_723_000)]
    [InlineData("95", 95_000)]
    [InlineData("0", 0)]
    public void TryParseClock_reads_typed_times(string text, long expected)
    {
        Assert.True(DisplayText.TryParseClock(text, out var ms));
        Assert.Equal(expected, ms);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("1:60")]
    [InlineData("1:2:3:4")]
    [InlineData("1:")]
    [InlineData("a:30")]
    [InlineData("-1:30")]
    [InlineData("1.5")]
    public void TryParseClock_rejects_anything_else(string? text) => Assert.False(DisplayText.TryParseClock(text, out _));

    [Fact]
    public void TryParseClock_reads_back_what_Clock_writes()
    {
        foreach (var ms in new long[] { 0, 45_000, 754_000, 4_354_000 })
        {
            Assert.True(DisplayText.TryParseClock(DisplayText.Clock(ms), out var back));
            Assert.Equal(ms, back);
        }
    }

    [Fact]
    public void Rating_uses_one_decimal_and_skips_zero()
    {
        Assert.Equal("★ 7.3", DisplayText.Rating(7.25));
        Assert.Null(DisplayText.Rating(0));
        Assert.Null(DisplayText.Rating(null));
    }

    [Fact]
    public void JoinParts_skips_empty_parts() =>
        Assert.Equal("2010 · 14m · ★ 7.3", DisplayText.JoinParts("2010", null, "14m", "", "★ 7.3"));

    [Fact]
    public void SeasonName_calls_season_zero_specials()
    {
        Assert.Equal("Specials", DisplayText.SeasonName(0));
        Assert.Equal("Season 2", DisplayText.SeasonName(2));
    }

    [Theory]
    [InlineData(1_503_238_553L, "1.4 GB")]
    [InlineData(734_003_200L, "700 MB")]
    [InlineData(2048L, "2 KB")]
    public void FileSize(long bytes, string expected) => Assert.Equal(expected, DisplayText.FileSize(bytes));

    [Theory]
    [InlineData(0.5, "today")]
    [InlineData(1, "1 day ago")]
    [InlineData(13, "13 days ago")]
    [InlineData(21, "3 weeks ago")]
    [InlineData(90, "3 months ago")]
    [InlineData(800, "2 years ago")]
    public void Ago(double daysOld, string expected)
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expected, DisplayText.Ago(now.AddDays(-daysOld), now));
    }
}
