using System.Text.RegularExpressions;
using Layover.Core.Parsing;

namespace Layover.Core;

/// <summary>An audio or subtitle track as <see cref="TrackChooser"/> sees it.</summary>
/// <param name="Language">Any spelling <see cref="LanguageCodes"/> understands ("en", "eng", "English").</param>
/// <param name="Description">The track title from the file ("SDH", "Forced", "Director's commentary").</param>
public sealed record TrackCandidate(int Id, string? Language, string? Description = null,
                                    bool IsExternal = false, bool IsForced = false, bool IsSdh = false)
{
    /// <summary>A track from the video file itself, with flags read from its title.</summary>
    public static TrackCandidate Embedded(int id, string? language, string? description) =>
        new(id, language, description, IsExternal: false,
            IsForced: TrackChooser.LooksForced(description), IsSdh: TrackChooser.LooksSdh(description));
}

/// <summary>
/// Picks the tracks a video starts with when the user hasn't chosen any for it yet.
/// Pure functions, so the rules can be unit tested without LibVLC.
/// </summary>
public static partial class TrackChooser
{
    /// <summary>LibVLC's id for "no subtitles".</summary>
    public const int Off = -1;

    /// <summary>
    /// The first track in the preferred language, passing over commentary tracks.
    /// Null means keep the file's default: no preference, or nothing in that language.
    /// </summary>
    public static int? Audio(IReadOnlyList<TrackCandidate> tracks, string? preferredLanguage)
    {
        if (LanguageCodes.Normalize(preferredLanguage) is not { } wanted) return null;
        return tracks.Where(t => LanguageOf(t) == wanted)
                     .OrderBy(t => IsCommentary(t) ? 1 : 0)   // stable: keeps file order otherwise
                     .FirstOrDefault()?.Id;
    }

    /// <summary>
    /// With a preferred language: a track in it, full subtitles before SDH before forced only, and a file
    /// next to the video before an embedded one (the user put it there on purpose).
    /// Otherwise, or when nothing is in that language: a forced track in the spoken language, which covers
    /// the foreign language scenes of a film you'd watch without subtitles. Failing that, off.
    /// </summary>
    /// <param name="spokenLanguage">The language of the audio track that will play.</param>
    public static int Subtitle(IReadOnlyList<TrackCandidate> tracks, string? preferredLanguage, string? spokenLanguage)
    {
        if (LanguageCodes.Normalize(preferredLanguage) is { } wanted)
        {
            var best = tracks.Where(t => LanguageOf(t) == wanted)
                             .OrderBy(t => t.IsForced ? 2 : t.IsSdh ? 1 : 0)
                             .ThenBy(t => t.IsExternal ? 0 : 1)
                             .FirstOrDefault();
            if (best is not null) return best.Id;
        }

        if (LanguageCodes.Normalize(spokenLanguage) is { } spoken &&
            tracks.FirstOrDefault(t => t.IsForced && LanguageOf(t) == spoken) is { } forced)
            return forced.Id;

        return Off;
    }

    /// <summary>"Forced", "English (forced)", "Foreign parts only".</summary>
    public static bool LooksForced(string? description) =>
        description is not null && ForcedPattern().IsMatch(description);

    /// <summary>"SDH", "English CC", "Hearing impaired".</summary>
    public static bool LooksSdh(string? description) =>
        description is not null && SdhPattern().IsMatch(description);

    private static bool IsCommentary(TrackCandidate t) =>
        t.Description?.Contains("commentary", StringComparison.OrdinalIgnoreCase) == true;

    // Some files leave the language field empty but name the track "English"
    private static string? LanguageOf(TrackCandidate t) =>
        LanguageCodes.Normalize(t.Language) ?? LanguageCodes.Normalize(t.Description);

    [GeneratedRegex(@"\bforced\b|\bforeign\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForcedPattern();

    // Upper case abbreviations only, so words like "chi" or "cc" in a title don't count
    [GeneratedRegex(@"\b(SDH|CC|HI)\b|(?i:hearing)", RegexOptions.None)]
    private static partial Regex SdhPattern();
}
