using System.Text.RegularExpressions;
using Layover.Core.Parsing;

namespace Layover.Core.Downloads;

/// <summary>Which audio to prefer when downloading a title not in English.</summary>
public enum DownloadAudio
{
    /// <summary>The title's own language: Japanese for anime, Korean for k-drama.</summary>
    Original,
    English,
    Any,
}

/// <summary>
/// How one language shows up in release names. Patterns are regex alternatives, matched case insensitively and
/// only as whole tokens (so "KOR" doesn't match inside "KORSUB", and "4GB" isn't the Chinese "GB" tag).
/// </summary>
/// <param name="Audio">Tags meaning the audio is in this language (a dub, for most languages). Null if none.</param>
/// <param name="Subtitles">Tags meaning subtitles in this language. Null if none are common.</param>
public sealed record LanguageTags(string Code, string Name, string? Audio, string? Subtitles);

/// <summary>Reads language hints from release names. Used for the Radarr and Sonarr rules and the release list.</summary>
public static class ReleaseLanguageHints
{
    public static readonly IReadOnlyList<LanguageTags> Languages =
    [
        new("en", "English", @"eng(lish)?[ ._-]?dub(bed|s)?|dubbed",
            @"eng(lish)?[ ._-]?(sub|subs|subbed|subtitles?)|engsubs?|(chs|cht|chi|kor)[ ._&+-]?eng|中英|简英|繁英"),
        new("ja", "Japanese", @"jpn|jap|japanese", null),
        new("ko", "Korean", @"kor|korean", @"kor[ ._-]?subs?|korsubs?"),
        new("zh", "Chinese", @"chn|chinese|mandarin|cantonese", @"chs|cht|gb|big5|chi[ ._-]?subs?|简|繁|简体|繁體|繁体|中英|中字|简中|繁中"),
        new("fr", "French", @"truefrench|french|vff|vfq", @"vostfr|subfrench|fr[ ._-]?subs?"),
        new("es", "Spanish", @"spanish|latino|castellano|español|espanol", @"subesp|espsub|vose|spa[ ._-]?subs?"),
        new("de", "German", @"german", @"ger[ ._-]?subs?|gersubs?"),
        new("it", "Italian", @"ita|italian", @"subita|ita[ ._-]?subs?"),
        new("pt", "Portuguese", @"portuguese|dublado", @"legendado"),
        new("ru", "Russian", @"rus|russian", @"rus[ ._-]?subs?"),
        new("hi", "Hindi", @"hindi", null),
    ];

    /// <summary>Several audio tracks: "Dual Audio" (usually the original and English) or "MULTi" (but not "MULTi-SUBS").</summary>
    public const string DualAudio = @"dual[ ._-]?audio|multi(?![ ._-]?subs?)";

    /// <summary>Wraps alternatives so they only match as whole tokens.</summary>
    public static string Token(string alternatives) => $"(?<![a-z0-9])({alternatives})(?![a-z0-9])";

    public static LanguageTags? For(string? code) =>
        LanguageCodes.Normalize(code) is { } c ? Languages.FirstOrDefault(l => l.Code == c) : null;

    public static string NameOf(string code) => For(code)?.Name ?? code;

    /// <summary>
    /// Plain words for what a release name says about languages: "English subtitles", "Dual audio",
    /// "Korean audio". Empty when the name says nothing.
    /// </summary>
    public static IReadOnlyList<string> Hints(string releaseTitle)
    {
        var hints = new List<string>();
        if (Matches(releaseTitle, DualAudio)) hints.Add("Dual audio");
        foreach (var language in Languages)
            if (language.Audio is { } audio && Matches(releaseTitle, audio))
                hints.Add(language.Code == "en" ? "English dub" : $"{language.Name} audio");
        foreach (var language in Languages)
            if (language.Subtitles is { } subs && Matches(releaseTitle, subs))
                hints.Add($"{language.Name} subtitles");
        return hints;
    }

    public static bool Matches(string text, string alternatives) =>
        Regex.IsMatch(text, Token(alternatives), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

/// <summary>One condition of a custom format: the release title matches (or, negated, doesn't match) a regex.</summary>
public sealed record FormatCondition(string Name, string Regex, bool Negate = false);

/// <summary>A Radarr or Sonarr custom format Layover owns. Every condition must hold.</summary>
public sealed record LanguageFormat(string Name, IReadOnlyList<FormatCondition> Conditions);

/// <summary>A quality profile Layover owns, for titles in one original language, with its custom format scores.</summary>
public sealed record LanguageProfile(string Language, string Name, IReadOnlyDictionary<string, int> Scores);

/// <summary>
/// The custom formats and profiles behind "Set up language rules". Conditions only ever look at release names:
/// Sonarr counts a release with no language tag as English, so its own Language condition would turn away
/// untagged anime and k-drama releases.
/// </summary>
public static class LanguageRules
{
    public const string Prefix = "Layover: ";
    public const int Bonus = 50;
    public const int SubtitleBonus = 100;
    public const int Refuse = -10000;

    /// <summary>The original languages that get a profile of their own.</summary>
    public static readonly IReadOnlyList<string> ProfileLanguages = ["ja", "ko", "zh"];

    public static string AudioFormat(LanguageTags language) => language.Code == "en" ? Prefix + "English dub" : $"{Prefix}{language.Name} audio";
    public const string DualAudioFormat = Prefix + "Dual audio";
    public const string WantedSubtitlesFormat = Prefix + "Wanted subtitles";
    public const string OtherSubtitlesFormat = Prefix + "Other subtitles";

    /// <summary>"Layover Korean".</summary>
    public static string ProfileName(string language) => "Layover " + ReleaseLanguageHints.NameOf(language);

    /// <summary>True for a format or profile Layover made, so it never touches anything else.</summary>
    public static bool IsOurs(string name) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) || ProfileLanguages.Any(l => name == ProfileName(l));

    /// <summary>The formats for the current settings. The same names every time, so a second run updates them.</summary>
    public static IReadOnlyList<LanguageFormat> Formats(string? subtitleLanguage)
    {
        var several = new FormatCondition("Not dual audio", ReleaseLanguageHints.Token(ReleaseLanguageHints.DualAudio), Negate: true);
        var formats = new List<LanguageFormat>
        {
            new(DualAudioFormat, [new("Dual audio", ReleaseLanguageHints.Token(ReleaseLanguageHints.DualAudio))]),
        };

        // One format per audio language. A MULTi or Dual Audio release isn't a dub, so it doesn't count.
        foreach (var language in ReleaseLanguageHints.Languages.Where(l => l.Audio is not null))
            formats.Add(new(AudioFormat(language), [new($"{language.Name} audio", ReleaseLanguageHints.Token(language.Audio!)), several]));

        if (ReleaseLanguageHints.For(subtitleLanguage) is { Subtitles: { } wanted } wantedLanguage)
        {
            var others = string.Join('|', ReleaseLanguageHints.Languages
                .Where(l => l.Code != wantedLanguage.Code && l.Subtitles is not null).Select(l => l.Subtitles));
            formats.Add(new(WantedSubtitlesFormat, [new($"{wantedLanguage.Name} subtitles", ReleaseLanguageHints.Token(wanted))]));
            // Other subtitles only count against a release when the wanted ones aren't there too (CHS&ENG is fine)
            formats.Add(new(OtherSubtitlesFormat,
            [
                new("Other subtitles", ReleaseLanguageHints.Token(others)),
                new($"No {wantedLanguage.Name} subtitles", ReleaseLanguageHints.Token(wanted), Negate: true),
            ]));
        }
        return formats;
    }

    /// <summary>The scores for the profile of one original language.</summary>
    public static LanguageProfile Profile(string language, DownloadAudio audio, string? subtitleLanguage)
    {
        var scores = new Dictionary<string, int>();
        if (audio != DownloadAudio.Any)
        {
            var wanted = audio == DownloadAudio.English ? "en" : language;
            scores[DualAudioFormat] = Bonus / 2;
            foreach (var l in ReleaseLanguageHints.Languages.Where(l => l.Audio is not null))
            {
                // With English chosen, the original language is neither rewarded nor refused
                if (l.Code == wanted) scores[AudioFormat(l)] = Bonus;
                else if (!(audio == DownloadAudio.English && l.Code == language)) scores[AudioFormat(l)] = Refuse;
            }
        }
        if (ReleaseLanguageHints.For(subtitleLanguage) is { Subtitles: not null })
        {
            scores[WantedSubtitlesFormat] = SubtitleBonus;
            scores[OtherSubtitlesFormat] = Refuse;
        }
        return new LanguageProfile(language, ProfileName(language), scores);
    }
}

/// <summary>Which profile and series type a title gets by default, and how to say so.</summary>
public static class DownloadLanguage
{
    /// <summary>The Layover profile language for a TMDB original language ("cn" is TMDB's Cantonese), or null.</summary>
    public static string? ProfileLanguage(string? originalLanguage) =>
        LanguageCodes.Normalize(originalLanguage) is { } code && LanguageRules.ProfileLanguages.Contains(code) ? code : null;

    /// <summary>Sonarr's Anime type numbers episodes the way Japanese anime releases do; other shows keep Standard.</summary>
    public static bool UseAnimeType(string? originalLanguage, bool isAnimation) =>
        isAnimation && LanguageCodes.Normalize(originalLanguage) == "ja";

    /// <summary>"Korean audio, English subtitles", for the Download menu.</summary>
    public static string Describe(string language, DownloadAudio audio, string? subtitleLanguage)
    {
        var parts = new List<string>();
        if (audio == DownloadAudio.Original) parts.Add($"{ReleaseLanguageHints.NameOf(language)} audio");
        else if (audio == DownloadAudio.English) parts.Add("English audio");
        if (ReleaseLanguageHints.For(subtitleLanguage) is { } sub) parts.Add($"{sub.Name} subtitles");
        return parts.Count == 0 ? "Any audio and subtitles" : string.Join(", ", parts);
    }
}

/// <summary>Compares a downloaded file's tracks with what was wanted.</summary>
public static class LanguageCheck
{
    /// <summary>
    /// What is missing, in words: "English subtitles", "Japanese audio". Empty when everything wanted is there,
    /// or when the tracks don't say their language (better quiet than a false alarm).
    /// </summary>
    /// <param name="audioLanguages">Audio track languages; null entries for tracks with no language.</param>
    /// <param name="subtitleLanguages">Subtitle languages, embedded tracks and files next to the video together.</param>
    /// <param name="originalLanguage">The title's original language, for <see cref="DownloadAudio.Original"/>.</param>
    public static IReadOnlyList<string> Missing(IReadOnlyList<string?> audioLanguages, IReadOnlyList<string?> subtitleLanguages,
                                                DownloadAudio audio, string? subtitleLanguage, string? originalLanguage)
    {
        var missing = new List<string>();
        var audioCodes = audioLanguages.Select(LanguageCodes.Normalize).ToList();
        var allAudioKnown = audioCodes.Count > 0 && audioCodes.All(c => c is not null);

        var wantedAudio = audio switch
        {
            DownloadAudio.Original => LanguageCodes.Normalize(originalLanguage),
            DownloadAudio.English => "en",
            _ => null,
        };
        if (wantedAudio is not null && allAudioKnown && !audioCodes.Contains(wantedAudio))
            missing.Add($"{LanguageName(wantedAudio)} audio");

        // Subtitles only matter when the audio isn't already in that language
        var wantedSub = LanguageCodes.Normalize(subtitleLanguage);
        if (wantedSub is not null && allAudioKnown && !audioCodes.Contains(wantedSub))
        {
            var subCodes = subtitleLanguages.Select(LanguageCodes.Normalize).ToList();
            if (!subCodes.Contains(wantedSub) && subCodes.All(c => c is not null))
                missing.Add($"{LanguageName(wantedSub)} subtitles");
        }
        return missing;
    }

    /// <summary>"Frieren S01E01 arrived without English subtitles".</summary>
    public static string Notice(string title, IReadOnlyList<string> missing) =>
        $"{title} arrived without {string.Join(" or ", missing)}";

    private static string LanguageName(string code) => MediaFormat.LanguageName(code) ?? ReleaseLanguageHints.NameOf(code);
}
