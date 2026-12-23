namespace Layover.Core;

/// <summary>Chapter helpers for the seek bar: where the marks go, what's under the mouse, and chapter jumps.</summary>
public static class Chapters
{
    /// <summary>Back within this long of a chapter's start goes to the chapter before, like a CD player.</summary>
    public const long RestartWindowMs = 3000;

    /// <summary>
    /// The chapters worth marking, in order: a file with a single chapter (or none) has nothing to mark, and
    /// chapters starting at 0 or past the end get no mark.
    /// </summary>
    public static IReadOnlyList<ChapterMark> Marks(IReadOnlyList<ChapterMark> chapters, long lengthMs)
    {
        if (chapters.Count < 2 || lengthMs <= 0) return [];
        return chapters.Where(c => c.StartMs > 0 && c.StartMs < lengthMs).OrderBy(c => c.StartMs).ToList();
    }

    /// <summary>The chapter playing at a position, or null before the first one starts.</summary>
    public static ChapterMark? At(IReadOnlyList<ChapterMark> chapters, long positionMs) =>
        chapters.Where(c => c.StartMs <= positionMs).MaxBy(c => c.StartMs);

    /// <summary>The name to show for a chapter: its own, unless that's empty or just a number or time.</summary>
    public static string? DisplayName(ChapterMark chapter, int index)
    {
        var name = chapter.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.All(c => char.IsDigit(c) || c is ':' or '.' or ' '))
            return $"Chapter {index + 1}";
        return name;
    }

    /// <summary>"Chapter 3" or the chapter's name at a position, for the seek bar's hover label.</summary>
    public static string? NameAt(IReadOnlyList<ChapterMark> chapters, long positionMs)
    {
        if (chapters.Count < 2) return null;
        var ordered = chapters.OrderBy(c => c.StartMs).ToList();
        var index = ordered.FindLastIndex(c => c.StartMs <= positionMs);
        return index < 0 ? null : DisplayName(ordered[index], index);
    }

    /// <summary>Where Page Down goes: the next chapter's start, or null in the last chapter.</summary>
    public static long? Next(IReadOnlyList<ChapterMark> chapters, long positionMs) =>
        chapters.Where(c => c.StartMs > positionMs + 500).Select(c => (long?)c.StartMs).Min();

    /// <summary>Where Page Up goes: this chapter's start, or the one before when just past a start.</summary>
    public static long? Previous(IReadOnlyList<ChapterMark> chapters, long positionMs)
    {
        if (chapters.Count < 2) return null;
        var starts = chapters.Select(c => c.StartMs).Order().ToList();
        var current = starts.FindLastIndex(s => s <= positionMs);
        if (current < 0) return 0;
        if (positionMs - starts[current] > RestartWindowMs) return starts[current];
        return current > 0 ? starts[current - 1] : 0;
    }
}
