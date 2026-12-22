namespace Layover.Core.Services;

public interface IImageCache
{
    /// <summary>
    /// Returns the local path of a TMDB image, downloading it first if it is not cached.
    /// Returns null when <paramref name="tmdbPath"/> is empty or the download fails.
    /// </summary>
    /// <param name="tmdbPath">TMDB image path, e.g. "/abc123.jpg".</param>
    /// <param name="size">TMDB size, e.g. "w342" or "w1280".</param>
    /// <param name="category">"movie" or "tv".</param>
    /// <param name="fileName">Name without extension, e.g. "poster", "backdrop", "season-01", "s01e01".</param>
    Task<string?> GetOrDownloadAsync(string? tmdbPath, string size, string category, int tmdbId, string fileName, CancellationToken ct);

    /// <summary>Bytes the cached images take on disk.</summary>
    long SizeInBytes();

    /// <summary>Deletes every cached image and returns the bytes freed. Files in use are skipped.</summary>
    long Clear();
}
