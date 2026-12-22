namespace Layover.Infrastructure.Scanning;

/// <summary>Which files count as videos and which folders the scanner skips.</summary>
public static class FileFilters
{
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".webm", ".ts", ".m2ts", ".mpg", ".mpeg", ".flv" };

    /// <summary>Bonus material folders (shown as Extras in a later version) and sample folders.</summary>
    public static readonly HashSet<string> IgnoredFolderNames = new(StringComparer.OrdinalIgnoreCase)
        { "extras", "featurettes", "behind the scenes", "deleted scenes", "trailers", "sample", "samples" };

    /// <summary>"sample" files under this size are release samples, not the movie.</summary>
    public const long SampleSizeLimit = 150L * 1024 * 1024;

    private const FileAttributes HiddenOrSystem = FileAttributes.Hidden | FileAttributes.System;

    public static bool IsVideo(FileInfo file) =>
        VideoExtensions.Contains(file.Extension)
        && (file.Attributes & HiddenOrSystem) == 0
        && !(file.Name.Contains("sample", StringComparison.OrdinalIgnoreCase) && file.Length < SampleSizeLimit);

    /// <summary>Extras folders, hidden or system folders ($RECYCLE.BIN, System Volume Information) and dot folders.</summary>
    public static bool IsIgnoredFolder(DirectoryInfo dir) =>
        IgnoredFolderNames.Contains(dir.Name)
        || dir.Name.StartsWith('.')
        || (dir.Attributes & HiddenOrSystem) != 0;
}
