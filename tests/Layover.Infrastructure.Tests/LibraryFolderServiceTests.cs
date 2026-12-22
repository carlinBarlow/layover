using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class LibraryFolderServiceTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private TestDatabase _db = null!;
    private LibraryFolderService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _service = new LibraryFolderService(_db);
        Directory.CreateDirectory(_disk.PathOf(@"Media\Movies"));
        Directory.CreateDirectory(_disk.PathOf(@"Media\TV"));
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Availability_reports_drives_that_come_and_go()
    {
        var movies = _disk.PathOf(@"Media\Movies");
        var tv = _disk.PathOf(@"Media\TV");
        await _service.AddAsync(movies, LibraryKind.Movies);
        await _service.AddAsync(tv, LibraryKind.TvShows);
        var unplugged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var service = new LibraryFolderService(_db, path => !unplugged.Contains(path));

        Assert.False((await service.RefreshAvailabilityAsync()).Any);   // nothing changed

        unplugged.Add(movies);
        var gone = await service.RefreshAvailabilityAsync();
        Assert.Empty(gone.Connected);
        Assert.Equal([movies], gone.Disconnected);
        Assert.False((await service.GetAllAsync()).Single(f => f.Kind == LibraryKind.Movies).IsAvailable);
        Assert.False((await service.RefreshAvailabilityAsync()).Any);   // reported once, not every poll

        unplugged.Clear();
        var back = await service.RefreshAvailabilityAsync();
        Assert.Equal([movies], back.Connected);
        Assert.Empty(back.Disconnected);
        Assert.All(await service.GetAllAsync(), f => Assert.True(f.IsAvailable));
    }

    [Fact]
    public async Task Adds_and_lists_folders()
    {
        await _service.AddAsync(_disk.PathOf(@"Media\Movies"), LibraryKind.Movies);
        await _service.AddAsync(_disk.PathOf(@"Media\TV"), LibraryKind.TvShows);

        var all = await _service.GetAllAsync();

        Assert.Equal([LibraryKind.Movies, LibraryKind.TvShows], all.Select(f => f.Kind));
        Assert.All(all, f => Assert.True(f.IsAvailable));
        Assert.All(all, f => Assert.Null(f.LastScannedUtc));
    }

    [Fact]
    public async Task Stores_path_without_trailing_separator()
    {
        var folder = await _service.AddAsync(_disk.PathOf(@"Media\Movies") + @"\", LibraryKind.Movies);

        Assert.Equal(_disk.PathOf(@"Media\Movies"), folder.Path);
    }

    [Fact]
    public async Task Rejects_folder_that_does_not_exist()
    {
        var ex = await Assert.ThrowsAsync<LibraryFolderException>(() =>
            _service.AddAsync(_disk.PathOf("Nope"), LibraryKind.Movies));

        Assert.Contains("could not be found", ex.Message);
    }

    [Fact]
    public async Task Rejects_duplicate_ignoring_case()
    {
        await _service.AddAsync(_disk.PathOf(@"Media\Movies"), LibraryKind.Movies);

        var ex = await Assert.ThrowsAsync<LibraryFolderException>(() =>
            _service.AddAsync(_disk.PathOf(@"media\MOVIES"), LibraryKind.TvShows));

        Assert.Contains("already in your library", ex.Message);
    }

    [Fact]
    public async Task Rejects_folder_inside_a_library()
    {
        await _service.AddAsync(_disk.PathOf("Media"), LibraryKind.Movies);

        var ex = await Assert.ThrowsAsync<LibraryFolderException>(() =>
            _service.AddAsync(_disk.PathOf(@"Media\TV"), LibraryKind.TvShows));

        Assert.Contains("is inside", ex.Message);
    }

    [Fact]
    public async Task Rejects_folder_containing_a_library()
    {
        await _service.AddAsync(_disk.PathOf(@"Media\Movies"), LibraryKind.Movies);

        var ex = await Assert.ThrowsAsync<LibraryFolderException>(() =>
            _service.AddAsync(_disk.PathOf("Media"), LibraryKind.Movies));

        Assert.Contains("contains", ex.Message);
    }

    [Fact]
    public async Task Allows_sibling_with_shared_name_prefix()
    {
        // "Movies 2" starts with "Movies" but is not inside it
        Directory.CreateDirectory(_disk.PathOf(@"Media\Movies 2"));
        await _service.AddAsync(_disk.PathOf(@"Media\Movies"), LibraryKind.Movies);

        await _service.AddAsync(_disk.PathOf(@"Media\Movies 2"), LibraryKind.Movies);

        Assert.Equal(2, (await _service.GetAllAsync()).Count);
    }

    [Fact]
    public async Task Remove_deletes_the_library_and_its_items()
    {
        _disk.Create(@"Media\Movies\A (2001)\A (2001).mkv", @"Media\TV\Show (2020)\Season 01\Show S01E01.mkv");
        var movies = await _service.AddAsync(_disk.PathOf(@"Media\Movies"), LibraryKind.Movies);
        await _service.AddAsync(_disk.PathOf(@"Media\TV"), LibraryKind.TvShows);
        await new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance).ScanAsync();

        await _service.RemoveAsync(movies.Id);

        await using var ctx = _db.CreateDbContext();
        Assert.Equal(0, await ctx.Movies.CountAsync());
        Assert.Equal(1, await ctx.Episodes.CountAsync());   // the TV library is untouched
        Assert.Single(await _service.GetAllAsync());
    }
}
