using System.Text.RegularExpressions;

namespace Layover.Core;

public enum ExtraCategory { Trailer, Featurette, BehindTheScenes, DeletedScene, Interview, Extra }

/// <summary>A bonus video for a movie or show: a trailer, featurette, deleted scene and so on.</summary>
/// <param name="Context">Where it came from when that helps, e.g. "Season 2" for a season's extras.</param>
public sealed record ExtraInfo(string FilePath, string Title, ExtraCategory Category, string? Context = null)
{
    /// <summary>"Season 2 · Deleted scene".</summary>
    public string Label => DisplayText.JoinParts(Context, Extras.CategoryName(Category));
}

/// <summary>
/// Recognises extras the way Jellyfin and Plex do: videos inside a folder named for the kind of extra
/// ("Featurettes", "Behind the Scenes"), or next to the movie with a suffix ("Inception-trailer.mkv").
/// </summary>
public static partial class Extras
{
    private static readonly Dictionary<string, ExtraCategory> FolderCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["extras"] = ExtraCategory.Extra,
        ["featurettes"] = ExtraCategory.Featurette,
        ["behind the scenes"] = ExtraCategory.BehindTheScenes,
        ["deleted scenes"] = ExtraCategory.DeletedScene,
        ["trailers"] = ExtraCategory.Trailer,
        ["interviews"] = ExtraCategory.Interview,
    };

    private static readonly Dictionary<string, ExtraCategory> SuffixCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trailer"] = ExtraCategory.Trailer,
        ["featurette"] = ExtraCategory.Featurette,
        ["behindthescenes"] = ExtraCategory.BehindTheScenes,
        ["deleted"] = ExtraCategory.DeletedScene,
        ["deletedscene"] = ExtraCategory.DeletedScene,
        ["interview"] = ExtraCategory.Interview,
        ["extra"] = ExtraCategory.Extra,
    };

    /// <summary>Folder names that hold extras (and that the library scan skips).</summary>
    public static IReadOnlyCollection<string> FolderNames => FolderCategories.Keys;

    // "Inception-trailer", "Inception - trailer", "Inception_featurette"; the tag must be the last word
    [GeneratedRegex(@"^(?<stem>.*?)\s*[-_]\s*(?<tag>[a-z]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SuffixRegex();

    public static ExtraCategory? CategoryForFolder(string folderName) =>
        FolderCategories.TryGetValue(folderName.Trim(), out var c) ? c : null;

    /// <summary>The category from a suffix ("-trailer"), with the name before it; null for an ordinary file.</summary>
    public static (ExtraCategory Category, string Stem)? FromSuffix(string fileNameWithoutExtension)
    {
        var m = SuffixRegex().Match(fileNameWithoutExtension);
        return m.Success && SuffixCategories.TryGetValue(m.Groups["tag"].Value, out var c) ? (c, m.Groups["stem"].Value) : null;
    }

    /// <summary>True for "Movie-trailer.mkv" style names, which the library scan leaves out.</summary>
    public static bool IsExtraFileName(string fileName) => FromSuffix(Path.GetFileNameWithoutExtension(fileName)) is not null;

    /// <summary>A readable title from a file name: "making_of.the.film" gives "Making of the film".</summary>
    public static string CleanTitle(string fileNameWithoutExtension)
    {
        var text = fileNameWithoutExtension;
        if (FromSuffix(text) is { } suffixed) text = suffixed.Stem;
        text = Regex.Replace(text.Replace('_', ' ').Replace('.', ' '), @"\s+", " ").Trim();
        if (text.Length == 0) return fileNameWithoutExtension;
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    public static string CategoryName(ExtraCategory category) => category switch
    {
        ExtraCategory.Trailer => "Trailer",
        ExtraCategory.Featurette => "Featurette",
        ExtraCategory.BehindTheScenes => "Behind the scenes",
        ExtraCategory.DeletedScene => "Deleted scene",
        ExtraCategory.Interview => "Interview",
        _ => "Extra",
    };

    /// <summary>Trailers first, then featurettes and so on; by title within each.</summary>
    public static IReadOnlyList<ExtraInfo> Sort(IEnumerable<ExtraInfo> extras) =>
        extras.OrderBy(e => e.Context is null ? 0 : 1).ThenBy(e => e.Context, StringComparer.CurrentCultureIgnoreCase)
              .ThenBy(e => e.Category).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
}
