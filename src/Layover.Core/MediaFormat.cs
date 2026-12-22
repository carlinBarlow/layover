using System.Globalization;
using Layover.Core.Parsing;

namespace Layover.Core;

/// <summary>
/// Friendly names for what's inside a file: "1080p HEVC", "AC3 5.1", "English · AAC Stereo".
/// The player reports codecs as FourCC codes ("h264", "a52 "), which mean nothing to most people.
/// </summary>
public static class MediaFormat
{
    private static readonly Dictionary<string, string> Codecs = new(StringComparer.OrdinalIgnoreCase)
    {
        // Video
        ["h264"] = "H.264", ["avc1"] = "H.264", ["x264"] = "H.264",
        ["hevc"] = "HEVC", ["h265"] = "HEVC", ["hvc1"] = "HEVC", ["hev1"] = "HEVC",
        ["av01"] = "AV1", ["vp90"] = "VP9", ["vp09"] = "VP9", ["vp80"] = "VP8",
        ["mp4v"] = "MPEG-4", ["xvid"] = "Xvid", ["divx"] = "DivX", ["dx50"] = "DivX", ["fmp4"] = "MPEG-4",
        ["mpgv"] = "MPEG-2", ["mp2v"] = "MPEG-2", ["mp1v"] = "MPEG-1",
        ["wvc1"] = "VC-1", ["wmv3"] = "WMV", ["wmv2"] = "WMV", ["mjpg"] = "MJPEG", ["theo"] = "Theora",

        // Audio
        ["mp4a"] = "AAC", ["a52"] = "AC3", ["ac-3"] = "AC3", ["ac3"] = "AC3", ["eac3"] = "E-AC3",
        ["dts"] = "DTS", ["mlp"] = "TrueHD", ["trhd"] = "TrueHD",
        ["flac"] = "FLAC", ["opus"] = "Opus", ["vorb"] = "Vorbis",
        ["mpga"] = "MP3", ["mp3"] = "MP3", ["mp2a"] = "MP2",
        ["araw"] = "PCM", ["lpcm"] = "PCM", ["s16l"] = "PCM", ["s24l"] = "PCM", ["fl32"] = "PCM",
        ["alac"] = "ALAC", ["wma2"] = "WMA", ["wmap"] = "WMA Pro",
    };

    /// <summary>Turns a FourCC number from the player into its four characters, e.g. "h264" or "a52 ".</summary>
    public static string FourCC(uint code) => new([
        (char)(code & 0xFF), (char)((code >> 8) & 0xFF), (char)((code >> 16) & 0xFF), (char)((code >> 24) & 0xFF)]);

    /// <summary>"H.264" for "h264", "AC3" for "a52 "; an unknown code is shown upper case ("ABCD").</summary>
    public static string? CodecName(string? fourcc)
    {
        var code = fourcc?.Trim().TrimStart('.');
        if (string.IsNullOrEmpty(code)) return null;
        return Codecs.TryGetValue(code, out var name) ? name : code.ToUpperInvariant();
    }

    /// <summary>
    /// "4K", "1080p", "720p", "480p". Judged by width first: a 1920 x 800 widescreen film is still 1080p.
    /// </summary>
    public static string? Resolution(int width, int height)
    {
        if (width <= 0 || height <= 0) return null;
        if (width >= 3200 || height >= 2000) return "4K";
        if (width >= 1800 || height >= 1000) return "1080p";
        if (width >= 1200 || height >= 700) return "720p";
        if (width >= 700 || height >= 540) return "576p";
        return "480p";
    }

    /// <summary>"Mono", "Stereo", "5.0", "5.1", "6.1", "7.1"; other counts as "3ch".</summary>
    public static string? Channels(int channels) => channels switch
    {
        <= 0 => null,
        1 => "Mono",
        2 => "Stereo",
        5 => "5.0",
        6 => "5.1",
        7 => "6.1",
        8 => "7.1",
        _ => $"{channels}ch",
    };

    /// <summary>"1080p HEVC"</summary>
    public static string? VideoLabel(int width, int height, string? fourcc) =>
        NullIfEmpty(string.Join(' ', new[] { Resolution(width, height), CodecName(fourcc) }.Where(p => p is not null)));

    /// <summary>"AC3 5.1"</summary>
    public static string? AudioLabel(string? fourcc, int channels) =>
        NullIfEmpty(string.Join(' ', new[] { CodecName(fourcc), Channels(channels) }.Where(p => p is not null)));

    /// <summary>"English", "Portuguese"; null when the code isn't a language (VLC writes "und" for undefined).</summary>
    public static string? LanguageName(string? code)
    {
        if (LanguageCodes.Normalize(code) is not { } two) return null;
        try { return CultureInfo.GetCultureInfo(two).EnglishName; }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>"English · AC3 5.1", or "Commentary · AAC Stereo" when the track has a title but no language.</summary>
    public static string AudioTrackName(string? language, string? description, string? fourcc, int channels, int number) =>
        NullIfEmpty(DisplayText.JoinParts(LanguageName(language) ?? CleanDescription(description), AudioLabel(fourcc, channels)))
        ?? $"Track {number}";

    /// <summary>"French", "English · SDH", "Spanish · External" for a subtitle file next to the video.</summary>
    public static string SubtitleTrackName(string? language, string? description, bool isExternal, int number)
    {
        var lang = LanguageName(language);
        var desc = CleanDescription(description);
        // Show the description only when it adds something ("SDH", "Forced", "Commentary")
        if (desc is not null && lang is not null && desc.Contains(lang, StringComparison.OrdinalIgnoreCase)) desc = null;
        return NullIfEmpty(DisplayText.JoinParts(lang ?? desc, lang is null ? null : desc, isExternal ? "External" : null))
            ?? $"Track {number}";
    }

    /// <summary>Makes repeated names unique: "French", "French (2)".</summary>
    public static IReadOnlyList<string> Disambiguate(IReadOnlyList<string> names)
    {
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(names.Count);
        foreach (var name in names)
        {
            seen[name] = seen.GetValueOrDefault(name) + 1;
            result.Add(seen[name] == 1 ? name : $"{name} ({seen[name]})");
        }
        return result;
    }

    // VLC fills Description with things like "AC3 5.1 @ 640 Kbps", which the codec label already covers
    private static string? CleanDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var d = description.Trim();
        return d.Contains(" @ ", StringComparison.Ordinal) || d.Contains("Kbps", StringComparison.OrdinalIgnoreCase) ? null : d;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
