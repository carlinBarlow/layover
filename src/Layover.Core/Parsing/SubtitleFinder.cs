namespace Layover.Core.Parsing;

/// <summary>
/// Finds external subtitle files that belong to a video. A subtitle belongs to "Movie (2010).mkv" when its
/// name is "Movie (2010).srt" or "Movie (2010).&lt;tags&gt;.srt", where tags give the language and flags,
/// e.g. "Movie (2010).es.forced.srt" or "Movie (2010).English.SDH.srt".
/// </summary>
public static class SubtitleFinder
{
    public static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx" };

    private static readonly HashSet<string> ForcedTags = new(StringComparer.OrdinalIgnoreCase) { "forced", "foreign" };

    // "hi" means hearing impaired here, not Hindi, matching Jellyfin's convention
    private static readonly HashSet<string> SdhTags = new(StringComparer.OrdinalIgnoreCase) { "sdh", "cc", "hi" };

    /// <summary>Lists the video's sidecar subtitles by reading its folder.</summary>
    public static IReadOnlyList<SubtitleFileInfo> FindSidecars(string videoPath)
    {
        var dir = Path.GetDirectoryName(videoPath);
        if (dir is null || !Directory.Exists(dir)) return [];
        return FindSidecars(videoPath, Directory.EnumerateFiles(dir));
    }

    /// <summary>Picks the video's sidecar subtitles out of <paramref name="filesInFolder"/> (testable without disk access).</summary>
    public static IReadOnlyList<SubtitleFileInfo> FindSidecars(string videoPath, IEnumerable<string> filesInFolder)
    {
        var files = filesInFolder.ToList();
        var result = new List<SubtitleFileInfo>();
        foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            // VobSub comes as an .idx + .sub pair; the player only needs the .idx
            if (Path.GetExtension(file).Equals(".sub", StringComparison.OrdinalIgnoreCase)
                && files.Contains(Path.ChangeExtension(file, ".idx"), StringComparer.OrdinalIgnoreCase))
                continue;

            if (Match(videoPath, file) is { } info) result.Add(info);
        }
        return result;
    }

    /// <summary>Returns the subtitle's details if it belongs to the video, otherwise null.</summary>
    public static SubtitleFileInfo? Match(string videoPath, string subtitlePath)
    {
        var ext = Path.GetExtension(subtitlePath);
        if (!Extensions.Contains(ext)) return null;

        var videoBase = Path.GetFileNameWithoutExtension(videoPath);
        var stem = Path.GetFileNameWithoutExtension(subtitlePath);

        if (stem.Equals(videoBase, StringComparison.OrdinalIgnoreCase))
            return new(subtitlePath, null, false, false);
        if (!stem.StartsWith(videoBase + ".", StringComparison.OrdinalIgnoreCase))
            return null;

        string? language = null;
        bool forced = false, sdh = false;
        foreach (var tag in stem[(videoBase.Length + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            // Flags first, so "hi" is read as hearing impaired rather than Hindi
            if (ForcedTags.Contains(tag)) forced = true;
            else if (SdhTags.Contains(tag)) sdh = true;
            else language ??= LanguageCodes.Normalize(tag);
        }
        return new(subtitlePath, language, forced, sdh);
    }
}
