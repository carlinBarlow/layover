namespace Layover.Core;

/// <summary>
/// What "Delete from library" sends to the Recycle Bin. Nothing outside the title is ever included: never a
/// library folder itself, never a folder that holds another title, and never a file belonging to another video.
/// </summary>
/// <param name="Paths">Files and folders to recycle, full paths.</param>
/// <param name="IsFolder">True when the title's whole folder goes (a show, or a movie in a folder of its own).</param>
public sealed record DeletionPlan(IReadOnlyList<string> Paths, bool IsFolder);

public static class LibraryDeletion
{
    /// <summary>
    /// A movie in a folder of its own (the only video there, no other title anywhere inside it) goes with its
    /// whole folder: subtitles, extras, artwork and all. A movie loose in the library, or sharing a folder,
    /// goes as its file plus the subtitles and extras named after it.
    /// </summary>
    /// <param name="filesInFolder">Every file next to the movie (full paths).</param>
    /// <param name="videosInFolder">How many videos share the folder, the movie included.</param>
    /// <param name="otherTitlesInside">Another movie or show of the library lives inside the movie's folder.</param>
    public static DeletionPlan ForMovie(string filePath, string libraryRoot, IReadOnlyList<string> filesInFolder,
                                        int videosInFolder, bool otherTitlesInside)
    {
        var dir = Path.GetDirectoryName(filePath)!;
        if (IsStrictlyInside(dir, libraryRoot) && videosInFolder <= 1 && !otherTitlesInside)
            return new DeletionPlan([Path.TrimEndingDirectorySeparator(dir)], IsFolder: true);

        return new DeletionPlan([filePath, .. Renaming.CompanionFiles(filePath, filesInFolder)], IsFolder: false);
    }

    /// <summary>A show goes with its folder. Null when that isn't safe: the folder is the library itself (or
    /// outside it), or another title of the library lives inside it.</summary>
    public static DeletionPlan? ForSeries(string folderPath, string libraryRoot, bool otherTitlesInside) =>
        IsStrictlyInside(folderPath, libraryRoot) && !otherTitlesInside
            ? new DeletionPlan([Path.TrimEndingDirectorySeparator(folderPath)], IsFolder: true)
            : null;

    /// <summary>True when <paramref name="path"/> is below <paramref name="folder"/>, not the folder itself.</summary>
    public static bool IsStrictlyInside(string path, string folder)
    {
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var prefix = Path.EndsInDirectorySeparator(f) ? f : f + Path.DirectorySeparatorChar;   // "D:\" keeps its separator
        return p.Length > prefix.Length && p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}
