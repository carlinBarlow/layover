using System.Globalization;
using Layover.Core;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Metadata;

/// <summary>
/// Downloads TMDB images once into %LOCALAPPDATA%\Layover\images\{category}\{tmdbId}\ and serves them from disk
/// after that, so artwork works offline.
/// </summary>
public sealed class ImageCache : IImageCache
{
    public const string HttpClientName = "tmdb-images";
    private const string BaseUrl = "https://image.tmdb.org/t/p/";

    private readonly IHttpClientFactory _http;
    private readonly ILogger<ImageCache> _log;
    private readonly string _root;

    /// <param name="root">Cache folder; defaults to <see cref="AppPaths.Images"/>. Tests pass a temp folder.</param>
    public ImageCache(IHttpClientFactory http, ILogger<ImageCache> log, string? root = null)
    {
        _http = http;
        _log = log;
        _root = root ?? AppPaths.Images;
    }

    public async Task<string?> GetOrDownloadAsync(string? tmdbPath, string size, string category, int tmdbId,
                                                  string fileName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tmdbPath)) return null;
        if (!IsSafeTmdbPath(tmdbPath))
        {
            _log.LogWarning("Ignoring unexpected TMDB image path {Path}", tmdbPath);
            return null;
        }

        var extension = Path.GetExtension(tmdbPath);
        var dir = Path.Combine(_root, category, tmdbId.ToString(CultureInfo.InvariantCulture));
        var file = Path.Combine(dir, fileName + (extension.Length > 0 ? extension : ".jpg"));
        if (File.Exists(file)) return file;

        // Unique temp name: two items sharing a TMDB id may download the same file at once
        var tmp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(dir);
            using var response = await _http.CreateClient(HttpClientName)
                .GetAsync(BaseUrl + size + tmdbPath, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            await using (var stream = File.Create(tmp))
                await response.Content.CopyToAsync(stream, ct);
            File.Move(tmp, file, overwrite: true);
            return file;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(tmp);
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Image download failed for {Path}: {Reason}", tmdbPath, ex.Message);
            TryDelete(tmp);
            return null;
        }
    }

    public long SizeInBytes() => Files().Sum(f => f.Length);

    public long Clear()
    {
        long freed = 0;
        foreach (var file in Files())
        {
            var size = file.Length;
            try { file.Delete(); freed += size; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning("Couldn't delete cached image {Path}: {Reason}", file.FullName, ex.Message);
            }
        }
        // Empty per item folders; each is recreated by its next download
        foreach (var dir in Directory.Exists(_root) ? Directory.GetDirectories(_root) : [])
        {
            try { Directory.Delete(dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // a file was in use
        }
        _log.LogInformation("Image cache cleared, {Bytes} bytes freed", freed);
        return freed;
    }

    private IEnumerable<FileInfo> Files() =>
        Directory.Exists(_root) ? new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories) : [];

    /// <summary>TMDB paths look like "/kqjL17yufvn9OVLyXYpvtyrFfak.jpg". Anything else is refused, so a bad value can't escape the cache folder.</summary>
    public static bool IsSafeTmdbPath(string path) =>
        path.Length > 1 && path[0] == '/' && path.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
        && !path.Contains("..", StringComparison.Ordinal);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
