using System.Net;
using Layover.Infrastructure.Metadata;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class ImageCacheTests : IDisposable
{
    private readonly TempFolder _disk = new();
    private readonly FakeHandler _handler = new();
    private readonly ImageCache _cache;

    public ImageCacheTests() =>
        _cache = new ImageCache(new FakeHttpClientFactory(_handler), NullLogger<ImageCache>.Instance, _disk.Root);

    public void Dispose() => _disk.Dispose();

    [Fact]
    public async Task Downloads_once_then_serves_from_disk()
    {
        var first = await _cache.GetOrDownloadAsync("/abc123.jpg", "w342", "movie", 603, "poster", default);
        var second = await _cache.GetOrDownloadAsync("/abc123.jpg", "w342", "movie", 603, "poster", default);

        Assert.Equal(Path.Combine(_disk.Root, "movie", "603", "poster.jpg"), first);
        Assert.Equal(first, second);
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(first!));
        Assert.Equal(["https://image.tmdb.org/t/p/w342/abc123.jpg"], _handler.Requests);
    }

    [Fact]
    public async Task Keeps_the_tmdb_file_extension()
    {
        var file = await _cache.GetOrDownloadAsync("/still.png", "w300", "tv", 1, "s01e01", default);
        Assert.EndsWith(Path.Combine("tv", "1", "s01e01.png"), file);
    }

    [Fact]
    public async Task Failed_download_returns_null_and_leaves_no_files()
    {
        _handler.Status = HttpStatusCode.NotFound;

        var file = await _cache.GetOrDownloadAsync("/gone.jpg", "w342", "movie", 1, "poster", default);

        Assert.Null(file);
        Assert.Empty(Directory.GetFiles(_disk.Root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Network_error_returns_null()
    {
        _handler.Throw = true;
        Assert.Null(await _cache.GetOrDownloadAsync("/abc.jpg", "w342", "movie", 1, "poster", default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task No_path_means_no_request(string? path)
    {
        Assert.Null(await _cache.GetOrDownloadAsync(path, "w342", "movie", 1, "poster", default));
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData("/../../evil.jpg")]
    [InlineData("/sub/dir.jpg")]
    [InlineData("abc.jpg")]
    [InlineData("/a\\b.jpg")]
    public async Task Refuses_paths_that_are_not_plain_tmdb_paths(string path)
    {
        Assert.False(ImageCache.IsSafeTmdbPath(path));
        Assert.Null(await _cache.GetOrDownloadAsync(path, "w342", "movie", 1, "poster", default));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Size_and_clear_cover_every_cached_file()
    {
        await _cache.GetOrDownloadAsync("/a.jpg", "w342", "movie", 1, "poster", default);
        await _cache.GetOrDownloadAsync("/b.jpg", "w300", "tv", 2, "s01e01", default);

        Assert.Equal(6, _cache.SizeInBytes());
        Assert.Equal(6, _cache.Clear());
        Assert.Equal(0, _cache.SizeInBytes());
        Assert.Empty(Directory.GetFileSystemEntries(_disk.Root));

        // Downloads again into the same deterministic path, so paths stored in the database stay valid
        var again = await _cache.GetOrDownloadAsync("/a.jpg", "w342", "movie", 1, "poster", default);
        Assert.Equal(Path.Combine(_disk.Root, "movie", "1", "poster.jpg"), again);
    }

    [Fact]
    public void Size_and_clear_work_before_anything_was_downloaded()
    {
        var empty = new ImageCache(new FakeHttpClientFactory(_handler), NullLogger<ImageCache>.Instance, _disk.PathOf("never-created"));

        Assert.Equal(0, empty.SizeInBytes());
        Assert.Equal(0, empty.Clear());
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool Throw { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!.ToString());
            if (Throw) throw new HttpRequestException("No route to host");
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent([1, 2, 3]) });
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
