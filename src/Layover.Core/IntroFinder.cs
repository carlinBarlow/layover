using System.Text.RegularExpressions;

namespace Layover.Core;

/// <summary>Where an episode's intro is, so the player can offer Skip Intro.</summary>
public sealed record IntroRange(long StartMs, long EndMs)
{
    /// <summary>The button shows from the start until a second before the end (skipping the last second is pointless).</summary>
    public bool Contains(long positionMs) => positionMs >= StartMs && positionMs < EndMs - 1000;
}

/// <summary>A chapter as the player reports it.</summary>
public sealed record ChapterMark(string? Name, long StartMs, long DurationMs);

/// <summary>
/// Finds the intro: from times set by hand for the show, otherwise from a chapter named like an intro
/// ("Intro", "Opening", "Opening Credits", "OP"). Pure functions, so the rules are unit tested.
/// </summary>
public static partial class IntroFinder
{
    /// <summary>Intros longer than this are probably a mislabelled chapter, not an intro.</summary>
    public const long MaxIntroMs = 5 * 60_000;

    [GeneratedRegex(@"^\s*(intro(duction)?|opening( (credits|theme|titles|song))?|op|title sequence|main titles?|theme( song)?)\s*$",
                    RegexOptions.IgnoreCase)]
    private static partial Regex IntroNameRegex();

    /// <summary>The show's own setting wins; then an intro chapter; otherwise null.</summary>
    /// <param name="lengthMs">The file's length, to drop a setting past its end (a shorter episode); 0 if unknown.</param>
    public static IntroRange? Find(long? showStartMs, long? showEndMs, IReadOnlyList<ChapterMark> chapters, long lengthMs)
    {
        if (FromSetting(showStartMs, showEndMs) is { } set && (lengthMs <= 0 || set.EndMs <= lengthMs)) return set;
        return FromChapters(chapters);
    }

    /// <summary>A valid setting has an end after its start; a missing start means the very beginning.</summary>
    public static IntroRange? FromSetting(long? startMs, long? endMs) =>
        endMs is { } end && end > (startMs ?? 0) ? new IntroRange(startMs ?? 0, end) : null;

    public static IntroRange? FromChapters(IReadOnlyList<ChapterMark> chapters)
    {
        foreach (var c in chapters)
        {
            if (c.Name is null || !IntroNameRegex().IsMatch(c.Name)) continue;
            if (c.DurationMs <= 0 || c.DurationMs > MaxIntroMs) continue;
            return new IntroRange(c.StartMs, c.StartMs + c.DurationMs);
        }
        return null;
    }
}
