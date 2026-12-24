using System.Text.RegularExpressions;
using Layover.Core.Models;
using Layover.Core.Parsing;

namespace Layover.Core;

/// <summary>A file moving to a new name (and maybe a new folder).</summary>
public sealed record FileMove(string From, string To);

/// <summary>
/// A suggested rename for one movie or episode: the video itself, the subtitles and suffixed extras named after
/// it, and for a movie alone in its folder, the folder too. All paths are as they are before anything moves.
/// </summary>
/// <param name="Root">The library folder, for showing short paths.</param>
/// <param name="FolderMove">The movie's own folder getting its new name; moved first, with everything in it.</param>
public sealed record RenameSuggestion(MediaKind Kind, int Id, string Root, FileMove Video, IReadOnlyList<FileMove> Companions,
                                      FileMove? FolderMove = null)
{
    /// <summary>Where the video ends up, after the folder move.</summary>
    public string NewPath => Video.To;

    /// <summary>Set when a file or folder already has the new name, so this one can't be renamed as suggested.</summary>
    public bool IsBlocked { get; init; }

    /// <summary>"Sintel (2010)\Sintel.2010.mkv", relative to the library folder.</summary>
    public string OldDisplay => Path.GetRelativePath(Root, Video.From);
    public string NewDisplay => Path.GetRelativePath(Root, Video.To);

    /// <summary>"Also renames 2 subtitles" and the like; empty when there's nothing else.</summary>
    public string CompanionText => Companions.Count switch
    {
        0 => "",
        1 => "Also renames 1 file named after it",
        var n => $"Also renames {n} files named after it",
    };

    /// <summary>Where a path from before the folder move is once the folder has moved.</summary>
    public string AfterFolderMove(string path)
    {
        if (FolderMove is null) return path;
        var from = Path.TrimEndingDirectorySeparator(FolderMove.From) + Path.DirectorySeparatorChar;
        return path.StartsWith(from, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(FolderMove.To, path[from.Length..])
            : path;
    }
}

/// <summary>
/// Works out the names the naming guide asks for: "Title (Year)\Title (Year).mkv" for movies and
/// "Show S01E02.mkv" for episodes. Pure: the caller lists the folder, so this is easy to test.
/// </summary>
public static partial class Renaming
{
    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    /// <summary>A title made safe for a file name: "Mission: Impossible" gives "Mission - Impossible".</summary>
    public static string SafeName(string text)
    {
        var s = text.Replace(": ", " - ").Replace(':', '-').Replace('/', '-').Replace('\\', '-');
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c.ToString(), "");
        s = Spaces().Replace(s, " ").Trim();
        return s.TrimEnd('.', ' ');   // Windows drops trailing dots and spaces itself, so the names would not match
    }

    public static string MovieName(string title, int? year)
    {
        var name = SafeName(title);
        return year is { } y ? $"{name} ({y})" : name;
    }

    public static string EpisodeName(string showTitle, int season, int episode, int? episodeEnd = null)
    {
        var code = $"S{season:00}E{episode:00}";
        if (episodeEnd is { } end && end > episode) code += $"-E{end:00}";
        return $"{SafeName(showTitle)} {code}";
    }

    /// <summary>
    /// The rename for a movie, or null when it already follows the guide. A movie that is the only video in its
    /// own folder gets the folder renamed too; one loose in the library or sharing a folder moves into a new
    /// folder of its own there.
    /// </summary>
    /// <param name="filesInFolder">Every file next to the movie (full paths).</param>
    /// <param name="videosInFolder">How many library videos share the folder, the movie included.</param>
    public static RenameSuggestion? ForMovie(int id, string filePath, string libraryRoot, string title, int? year,
                                             IReadOnlyList<string> filesInFolder, int videosInFolder)
    {
        var name = MovieName(title, year);
        if (name.Length == 0) return null;
        var dir = Path.GetDirectoryName(filePath)!;
        var ext = Path.GetExtension(filePath);
        var isRoot = SamePath(dir, libraryRoot);
        var ownFolder = !isRoot && videosInFolder <= 1;

        FileMove? folderMove = null;
        string newDir;
        if (ownFolder)
        {
            newDir = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dir))!, name);
            if (!string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), name, StringComparison.Ordinal))
                folderMove = new FileMove(dir, newDir);
        }
        else newDir = Path.Combine(dir, name);

        var newPath = Path.Combine(newDir, name + ext);
        var currentAfterFolder = folderMove is null ? filePath : Path.Combine(newDir, Path.GetFileName(filePath));
        if (folderMove is null && string.Equals(currentAfterFolder, newPath, StringComparison.Ordinal)) return null;

        var companions = Companions(filePath, filesInFolder, newDir, name);
        return new RenameSuggestion(MediaKind.Movie, id, libraryRoot, new FileMove(filePath, newPath), companions, folderMove);
    }

    /// <summary>The rename for an episode (in the folder it's in), or null when it already follows the guide.</summary>
    public static RenameSuggestion? ForEpisode(int id, string filePath, string libraryRoot, string showTitle, int season,
                                               int episode, int? episodeEnd, IReadOnlyList<string> filesInFolder)
    {
        var name = EpisodeName(showTitle, season, episode, episodeEnd);
        var dir = Path.GetDirectoryName(filePath)!;
        var newPath = Path.Combine(dir, name + Path.GetExtension(filePath));
        if (string.Equals(newPath, filePath, StringComparison.Ordinal)) return null;
        return new RenameSuggestion(MediaKind.Episode, id, libraryRoot, new FileMove(filePath, newPath),
                                    Companions(filePath, filesInFolder, dir, name));
    }

    /// <summary>Subtitles ("Old.en.srt") and suffixed extras ("Old-trailer.mkv") named after the video, given the
    /// same new name with their own endings kept.</summary>
    private static List<FileMove> Companions(string videoPath, IReadOnlyList<string> filesInFolder, string newDir, string newStem)
    {
        var oldStem = Path.GetFileNameWithoutExtension(videoPath);
        return CompanionFiles(videoPath, filesInFolder)
            .Select(file => new FileMove(file, Path.Combine(newDir, newStem + Path.GetFileName(file)[oldStem.Length..])))
            .ToList();
    }

    /// <summary>The files in <paramref name="filesInFolder"/> that belong to a video by name: subtitles
    /// ("Name.en.srt") and suffixed extras ("Name-trailer.mkv"). Each starts with the video's name.</summary>
    public static IReadOnlyList<string> CompanionFiles(string videoPath, IReadOnlyList<string> filesInFolder)
    {
        var stem = Path.GetFileNameWithoutExtension(videoPath);
        var found = new List<string>();
        foreach (var file in filesInFolder)
        {
            if (SamePath(file, videoPath)) continue;
            var fileName = Path.GetFileName(file);
            var isSubtitle = SubtitleFinder.Extensions.Contains(Path.GetExtension(file))
                && (Path.GetFileNameWithoutExtension(file).Equals(stem, StringComparison.OrdinalIgnoreCase)
                    || fileName.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase));
            var isExtra = Extras.FromSuffix(Path.GetFileNameWithoutExtension(file)) is { } tagged
                && tagged.Stem.Trim().Equals(stem, StringComparison.OrdinalIgnoreCase);
            if (isSubtitle || isExtra) found.Add(file);
        }
        return found;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
