namespace Layover.Core.Tests;

public class IntroFinderTests
{
    private static ChapterMark Ch(string? name, long startS, long lengthS) => new(name, startS * 1000, lengthS * 1000);

    [Theory]
    [InlineData("Intro")]
    [InlineData("intro")]
    [InlineData("Opening")]
    [InlineData("Opening Credits")]
    [InlineData("Opening Theme")]
    [InlineData("OP")]
    [InlineData("Title Sequence")]
    [InlineData(" Main Title ")]
    public void Chapters_named_like_an_intro_are_found(string name)
    {
        var intro = IntroFinder.FromChapters([Ch("Prologue", 0, 120), Ch(name, 120, 60), Ch("Chapter 3", 180, 900)]);
        Assert.Equal(new IntroRange(120_000, 180_000), intro);
    }

    [Theory]
    [InlineData("Chapter 1")]
    [InlineData("Introducing the cast")]
    [InlineData("Operation Overlord")]
    [InlineData("Ending")]
    [InlineData(null)]
    public void Other_chapters_are_not_intros(string? name)
    {
        Assert.Null(IntroFinder.FromChapters([Ch(name, 0, 60), Ch("Chapter 2", 60, 900)]));
    }

    [Fact]
    public void An_intro_chapter_longer_than_five_minutes_is_ignored()
    {
        Assert.Null(IntroFinder.FromChapters([Ch("Intro", 0, 301)]));
        Assert.NotNull(IntroFinder.FromChapters([Ch("Intro", 0, 300)]));
    }

    [Fact]
    public void The_show_setting_wins_over_chapters()
    {
        var intro = IntroFinder.Find(30_000, 90_000, [Ch("Intro", 0, 60)], lengthMs: 2_400_000);
        Assert.Equal(new IntroRange(30_000, 90_000), intro);
    }

    [Fact]
    public void A_setting_without_a_start_begins_at_zero_and_one_without_an_end_is_ignored()
    {
        Assert.Equal(new IntroRange(0, 90_000), IntroFinder.FromSetting(null, 90_000));
        Assert.Null(IntroFinder.FromSetting(30_000, null));
        Assert.Null(IntroFinder.FromSetting(90_000, 30_000));
    }

    [Fact]
    public void A_setting_past_the_end_of_a_short_file_falls_back_to_chapters()
    {
        Assert.Equal(new IntroRange(0, 60_000), IntroFinder.Find(600_000, 660_000, [Ch("Intro", 0, 60)], lengthMs: 300_000));
        Assert.Null(IntroFinder.Find(600_000, 660_000, [], lengthMs: 300_000));
        // Length not known yet: trust the setting
        Assert.Equal(new IntroRange(600_000, 660_000), IntroFinder.Find(600_000, 660_000, [], lengthMs: 0));
    }

    [Fact]
    public void The_button_shows_from_the_start_until_a_second_before_the_end()
    {
        var intro = new IntroRange(10_000, 70_000);
        Assert.False(intro.Contains(9_999));
        Assert.True(intro.Contains(10_000));
        Assert.True(intro.Contains(68_999));
        Assert.False(intro.Contains(69_000));
    }
}
