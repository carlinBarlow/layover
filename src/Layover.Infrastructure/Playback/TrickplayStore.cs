using System.Text.Json;
using Layover.Core;
using Layover.Core.Models;

namespace Layover.Infrastructure.Playback;

/// <summary>
/// Seek bar previews on disk: one folder per title (movie-12, episode-40) holding manifest.json and the sheets.
/// A title's previews are written to a ".tmp" folder first and moved into place when complete, so a half made
/// set is never read.
/// </summary>
public sealed class TrickplayStore(string? root = null)
{
    private const string ManifestName = "manifest.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Root { get; } = root ?? AppPaths.Trickplay;

    public string FolderFor(MediaKind kind, int id) => Path.Combine(Root, Key(kind, id));

    public static string Key(MediaKind kind, int id) => $"{(kind == MediaKind.Movie ? "movie" : "episode")}-{id}";

    /// <summary>The title's manifest, or null when it has no previews (or they can't be read).</summary>
    public TrickplayManifest? Load(MediaKind kind, int id)
    {
        var path = Path.Combine(FolderFor(kind, id), ManifestName);
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<TrickplayManifest>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string SheetPath(MediaKind kind, int id, int sheet) => Path.Combine(FolderFor(kind, id), TrickplayManifest.SheetName(sheet));

    /// <summary>An empty folder to write a new set into; pass it to <see cref="Commit"/> when done.</summary>
    public string BeginWrite(MediaKind kind, int id)
    {
        var temp = FolderFor(kind, id) + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        return temp;
    }

    /// <summary>Writes the manifest and swaps the finished set in for any older one.</summary>
    public void Commit(MediaKind kind, int id, string tempFolder, TrickplayManifest manifest)
    {
        File.WriteAllText(Path.Combine(tempFolder, ManifestName), JsonSerializer.Serialize(manifest, Json));
        var final = FolderFor(kind, id);
        if (Directory.Exists(final)) Directory.Delete(final, recursive: true);
        Directory.Move(tempFolder, final);
    }

    /// <summary>Throws away an unfinished set (cancelled or failed).</summary>
    public void Abandon(string tempFolder)
    {
        try { if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder, recursive: true); }
        catch (IOException) { }
    }

    public void Delete(MediaKind kind, int id)
    {
        var folder = FolderFor(kind, id);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    /// <summary>Deletes every preview. Returns the bytes freed.</summary>
    public long DeleteAll()
    {
        var size = SizeInBytes();
        if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        return size;
    }

    /// <summary>Removes folders for titles no longer in the library, and leftovers of interrupted runs.</summary>
    public int RemoveExcept(IReadOnlySet<string> keepKeys)
    {
        if (!Directory.Exists(Root)) return 0;
        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var name = Path.GetFileName(dir);
            if (keepKeys.Contains(name)) continue;
            try { Directory.Delete(dir, recursive: true); removed++; }
            catch (IOException) { }
        }
        return removed;
    }

    public long SizeInBytes() => Directory.Exists(Root)
        ? new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length)
        : 0;
}
