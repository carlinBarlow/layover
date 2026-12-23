using Layover.Core;

namespace Layover.Infrastructure.Scanning;

/// <summary>Which files count as videos and which folders the scanner skips.</summary>
public static class FileFilters
{
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".webm", ".ts", ".m2ts", ".mpg", ".mpeg", ".flv" };

    /// <summary>Bonus material folders (shown as Extras on detail pages instead) and sample folders.</summary>
    public static readonly HashSet<string> IgnoredFolderNames = new(Extras.FolderNames.Append("sample").Append("samples"),
                                                                     StringComparer.OrdinalIgnoreCase);

    /// <summary>"sample" files under this size are release samples, not the movie.</summary>
    public const long SampleSizeLimit = 150L * 1024 * 1024;

    private const FileAttributes HiddenOrSystem = FileAttributes.Hidden | FileAttributes.System;

    /// <summary>A movie or episode: a visible video file that isn't a release sample or a named extra ("-trailer").</summary>
    public static bool IsVideo(FileInfo file) =>
        IsVideoFile(file)
        && !(file.Name.Contains("sample", StringComparison.OrdinalIgnoreCase) && file.Length < SampleSizeLimit)
        && !Extras.IsExtraFileName(file.Name);

    /// <summary>Any visible video file, extras included.</summary>
    public static bool IsVideoFile(FileInfo file) =>
        VideoExtensions.Contains(file.Extension) && (file.Attributes & HiddenOrSystem) == 0;

    /// <summary>Extras folders, hidden or system folders ($RECYCLE.BIN, System Volume Information) and dot folders.</summary>
    public static bool IsIgnoredFolder(DirectoryInfo dir) =>
        IgnoredFolderNames.Contains(dir.Name)
        || dir.Name.StartsWith('.')
        || (dir.Attributes & HiddenOrSystem) != 0;
}
