using Layover.Core.Models;
using Layover.Core.Services;

namespace Layover.App.ViewModels.Items;

/// <summary>One library folder as shown in Settings.</summary>
public sealed class LibraryFolderRow(LibraryFolderInfo info)
{
    public int Id => info.Id;
    public string Path => info.Path;
    public bool IsUnavailable => !info.IsAvailable;

    /// <summary>Film strip for Movies, TV for TV Shows (Segoe Fluent Icons).</summary>
    public string Glyph => info.Kind == LibraryKind.Movies ? "\uE8B2" : "\uE7F4";

    /// <summary>e.g. "Movies · 3 movies · Scanned 22/12/2026 14:03"</summary>
    public string Details
    {
        get
        {
            var contents = info.Kind == LibraryKind.Movies
                ? ShellViewModel.Count(info.ItemCount, "movie")
                : $"{ShellViewModel.Count(info.ItemCount, "show")}, {ShellViewModel.Count(info.EpisodeCount, "episode")}";
            var scanned = info.LastScannedUtc is { } t ? $"Scanned {t.ToLocalTime():g}" : "Not scanned yet";
            var kind = info.Kind == LibraryKind.Movies ? "Movies" : "TV Shows";
            return $"{kind} · {contents} · {scanned}";
        }
    }
}
