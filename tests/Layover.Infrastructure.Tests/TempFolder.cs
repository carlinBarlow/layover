namespace Layover.Infrastructure.Tests;

/// <summary>A throwaway folder tree for scanner tests, deleted on dispose.</summary>
public sealed class TempFolder : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "LayoverTests", Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Root);

    public string PathOf(string relative) => Path.Combine(Root, relative);

    /// <summary>Creates small files (content does not matter to the scanner) and returns their full paths.</summary>
    public string[] Create(params string[] relativePaths) => relativePaths.Select(rel =>
    {
        var full = PathOf(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, [1, 2, 3]);
        return full;
    }).ToArray();

    public void Delete(string relative)
    {
        var full = PathOf(relative);
        if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        else File.Delete(full);
    }

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
    }
}
