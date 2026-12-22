using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Library;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Tests;

public sealed class MediaInfoServiceTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private readonly FakeProbe _probe = new();
    private TestDatabase _db = null!;
    private MediaInfoService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _service = new MediaInfoService(_db, _probe);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task First_visit_probes_the_file_and_saves_the_result()
    {
        var id = await AddMovie(@"Film (2020)\Film (2020).mkv");
        _probe.Result = new MediaTechInfo("1080p HEVC", "AC3 5.1");

        var info = await _service.GetMovieTechInfoAsync(id);

        Assert.Equal(new MediaTechInfo("1080p HEVC", "AC3 5.1"), info);
        await using var db = _db.CreateDbContext();
        var movie = await db.Movies.SingleAsync();
        Assert.Equal(("1080p HEVC", "AC3 5.1"), (movie.VideoInfo, movie.AudioInfo));
    }

    [Fact]
    public async Task Later_visits_use_the_saved_result_even_with_the_drive_unplugged()
    {
        var id = await AddMovie(@"Film (2020)\Film (2020).mkv");
        _probe.Result = new MediaTechInfo("720p H.264", "AAC Stereo");
        await _service.GetMovieTechInfoAsync(id);
        _disk.Delete("Movies");

        var info = await _service.GetMovieTechInfoAsync(id);

        Assert.Equal("720p H.264", info?.Video);
        Assert.Equal(1, _probe.Calls);
    }

    [Fact]
    public async Task A_missing_file_is_not_probed()
    {
        var id = await AddMovie(@"Film (2020)\Film (2020).mkv");
        _disk.Delete("Movies");

        Assert.Null(await _service.GetMovieTechInfoAsync(id));
        Assert.Equal(0, _probe.Calls);
    }

    [Fact]
    public async Task A_failed_probe_saves_nothing_so_the_next_visit_tries_again()
    {
        var id = await AddMovie(@"Film (2020)\Film (2020).mkv");
        _probe.Result = null;

        Assert.Null(await _service.GetMovieTechInfoAsync(id));
        Assert.Null(await _service.GetMovieTechInfoAsync(id));
        Assert.Equal(2, _probe.Calls);
    }

    [Fact]
    public async Task Unknown_movie_gives_null()
    {
        Assert.Null(await _service.GetMovieTechInfoAsync(404));
    }

    private async Task<int> AddMovie(string relativePath)
    {
        var path = _disk.PathOf(Path.Combine("Movies", relativePath));
        _disk.Create(Path.Combine("Movies", relativePath));
        await using var db = _db.CreateDbContext();
        var folder = new LibraryFolder { Path = _disk.PathOf("Movies"), Kind = LibraryKind.Movies };
        var movie = new Movie { FilePath = path, Title = "Film", LibraryFolder = folder };
        db.Movies.Add(movie);
        await db.SaveChangesAsync();
        return movie.Id;
    }

    private sealed class FakeProbe : IMediaProbe
    {
        public MediaTechInfo? Result { get; set; }
        public int Calls { get; private set; }

        public Task<MediaTechInfo?> ProbeAsync(string path, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }
}
