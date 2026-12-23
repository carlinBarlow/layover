namespace Layover.Core.Tests;

public sealed class ChaptersTests
{
    private static readonly ChapterMark[] Sintel =
    [
        new(" Chapter 01", 0, 103_125), new(" Chapter 02", 103_125, 45_542), new("Dragon", 148_667, 201_125),
        new(null, 349_792, 87_416), new("12:00", 437_208, 34_867),
    ];

    [Fact]
    public void Marks_skip_the_start_and_anything_past_the_end()
    {
        var marks = Chapters.Marks(Sintel, 400_000);
        Assert.Equal([103_125L, 148_667L, 349_792L], marks.Select(m => m.StartMs));
    }

    [Fact]
    public void One_chapter_or_unknown_length_has_no_marks()
    {
        Assert.Empty(Chapters.Marks([new ChapterMark("Only", 0, 1000)], 1000));
        Assert.Empty(Chapters.Marks(Sintel, 0));
    }

    [Theory]
    [InlineData(0, "Chapter 01")]
    [InlineData(103_125, "Chapter 02")]
    [InlineData(200_000, "Dragon")]
    [InlineData(350_000, "Chapter 4")]     // no name
    [InlineData(500_000, "Chapter 5")]     // a time isn't a name
    public void The_chapter_under_the_mouse_is_named(long ms, string name) =>
        Assert.Equal(name, Chapters.NameAt(Sintel, ms));

    [Fact]
    public void No_name_without_chapters() => Assert.Null(Chapters.NameAt([], 1000));

    [Fact]
    public void Next_goes_to_the_following_start_and_stops_at_the_last()
    {
        Assert.Equal(103_125, Chapters.Next(Sintel, 5_000));
        Assert.Equal(148_667, Chapters.Next(Sintel, 103_125));   // already at a start
        Assert.Null(Chapters.Next(Sintel, 440_000));
    }

    [Fact]
    public void Previous_restarts_the_chapter_unless_just_past_its_start()
    {
        Assert.Equal(148_667, Chapters.Previous(Sintel, 200_000));
        Assert.Equal(103_125, Chapters.Previous(Sintel, 150_000));   // within 3 s of a start: the one before
        Assert.Equal(0, Chapters.Previous(Sintel, 1_000));
        Assert.Null(Chapters.Previous([], 1_000));
    }

    [Fact]
    public void At_finds_the_playing_chapter_in_any_order()
    {
        var shuffled = Sintel.Reverse().ToList();
        Assert.Equal("Dragon", Chapters.At(shuffled, 300_000)!.Name);
    }
}
