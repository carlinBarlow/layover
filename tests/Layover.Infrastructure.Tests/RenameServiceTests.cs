using Layover.Core;
using Layover.Core.Models;
using Layover.Infrastructure.Library;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class RenameServiceTests : IAsyncLifetime
{
    private readonly TempFolder _disk = new();
    private TestDatabase _db = null!;
    private LibraryScanner _scanner = null!;
    private RenameService _renames = null!;

    public async Task InitializeAsync()
    {
        _db = await TestDatabase.CreateAsync();
        _scanner = new LibraryScanner(_db, NullLogger<LibraryScanner>.Instance);
        _renames = new RenameService(_db, NullLogger<RenameService>.Instance);
    }

    public Task DisposeAsync()
    {
        _db.Dispose();
        _disk.Dispose();
        return Task.CompletedTask;
    }

    private async Task AddLibraries()
    {
        var folders = new LibraryFolderService(_db);
        if (Directory.Exists(_disk.PathOf("Movies"))) await folders.AddAsync(_disk.PathOf("Movies"), LibraryKind.Movies);
        if (Directory.Exists(_disk.PathOf("TV"))) await folders.AddAsync(_disk.PathOf("TV"), LibraryKind.TvShows);
        await _scanner.ScanAsync();
    }

    [Fact]
    public async Task Suggests_names_only_for_files_that_need_them()
    {
        _disk.Create(
            @"Movies\Heat (1995)\Heat (1995).mkv",                       // already tidy
            @"Movies\Tears.of.Steel.2012.720p.WEB.x264.mov",
            @"Movies\Tears.of.Steel.2012.720p.WEB.x264.en.srt",
            @"TV\The Show\Season 1\the.show.s01e02.720p.mkv",
            @"TV\The Show\Season 1\The Show S01E01.mkv");                // already tidy
        await AddLibraries();

        var suggestions = await _renames.GetSuggestionsAsync();

        Assert.Equal(
        [
            (MediaKind.Movie, @"Tears of Steel (2012)\Tears of Steel (2012).mov"),
            (MediaKind.Episode, @"The Show\Season 1\The Show S01E02.mkv"),
        ], suggestions.Select(s => (s.Kind, s.NewDisplay)));
        Assert.Single(suggestions[0].Companions);
    }

    [Fact]
    public async Task Renaming_moves_files_and_keeps_watch_history()
    {
        _disk.Create(
            @"Movies\heat.1995.1080p\Heat.1995.1080p.BluRay.mkv",
            @"Movies\heat.1995.1080p\Heat.1995.1080p.BluRay.en.srt",
            @"Movies\heat.1995.1080p\Featurettes\Making of.mkv");
        await AddLibraries();
        int id;
        await using (var db = _db.CreateDbContext())
        {
            id = await db.Movies.Select(m => m.Id).SingleAsync();
            await db.Movies.ExecuteUpdateAsync(u => u.SetProperty(m => m.Title, "Heat"));   // as TMDB would name it
            db.PlaybackStates.Add(new PlaybackState
            {
                Kind = MediaKind.Movie, MediaId = id, PositionMs = 60_000, DurationMs = 600_000,
                ExternalSubtitlePath = _disk.PathOf(@"Movies\heat.1995.1080p\Heat.1995.1080p.BluRay.en.srt"),
            });
            await db.SaveChangesAsync();
        }

        var suggestions = await _renames.GetSuggestionsAsync();
        var result = await _renames.ApplyAsync(suggestions);

        Assert.Equal(1, result.Renamed);
        Assert.Empty(result.Problems);
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Heat (1995)\Heat (1995).mkv")));
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Heat (1995)\Heat (1995).en.srt")));
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Heat (1995)\Featurettes\Making of.mkv")));   // moved with the folder
        Assert.False(Directory.Exists(_disk.PathOf(@"Movies\heat.1995.1080p")));

        await using (var db = _db.CreateDbContext())
        {
            var movie = await db.Movies.SingleAsync();
            Assert.Equal(id, movie.Id);
            Assert.Equal(_disk.PathOf(@"Movies\Heat (1995)\Heat (1995).mkv"), movie.FilePath);
            var state = await db.PlaybackStates.SingleAsync();
            Assert.Equal(60_000, state.PositionMs);
            Assert.Equal(_disk.PathOf(@"Movies\Heat (1995)\Heat (1995).en.srt"), state.ExternalSubtitlePath);
        }

        // The next scan finds the same movie where the library expects it: nothing added, nothing missing
        var summary = await _scanner.ScanAsync();
        Assert.Equal((0, 0), (summary!.MoviesAdded, summary.Missing));
        Assert.Empty(await _renames.GetSuggestionsAsync());
    }

    [Fact]
    public async Task Loose_movie_and_episode_are_renamed_in_place()
    {
        _disk.Create(
            @"Movies\Tears.of.Steel.2012.720p.WEB.x264.mov",
            @"Movies\Tears.of.Steel.2012.720p.WEB.x264.es.srt",
            @"TV\Show\Season 01\show.1x02.mkv");
        await AddLibraries();

        var result = await _renames.ApplyAsync(await _renames.GetSuggestionsAsync());

        Assert.Equal(2, result.Renamed);
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Tears of Steel (2012)\Tears of Steel (2012).mov")));
        Assert.True(File.Exists(_disk.PathOf(@"Movies\Tears of Steel (2012)\Tears of Steel (2012).es.srt")));
        Assert.True(File.Exists(_disk.PathOf(@"TV\Show\Season 01\Show S01E02.mkv")));
        var summary = await _scanner.ScanAsync();
        Assert.Equal((0, 0, 0), (summary!.MoviesAdded, summary.EpisodesAdded, summary.Missing));
    }

    [Fact]
    public async Task A_name_clash_is_reported_and_nothing_moves()
    {
        _disk.Create(@"TV\Show\Season 01\show.1x02.mkv");
        await AddLibraries();
        var suggestions = await _renames.GetSuggestionsAsync();
        _disk.Create(@"TV\Show\Season 01\Show S01E02.mkv");             // appears before Rename is pressed

        var result = await _renames.ApplyAsync(suggestions);

        Assert.Equal(0, result.Renamed);
        Assert.Contains("already exists", Assert.Single(result.Problems));
        Assert.True(File.Exists(_disk.PathOf(@"TV\Show\Season 01\show.1x02.mkv")));
        await using var db = _db.CreateDbContext();
        Assert.EndsWith("show.1x02.mkv", (await db.Episodes.SingleAsync()).FilePath);
    }

    [Fact]
    public async Task Suggestion_whose_new_name_is_taken_is_marked_blocked()
    {
        _disk.Create(
            @"Movies\Heat (1995)\Heat (1995).mkv",
            @"Movies\heat.1995.720p\heat.720p.mkv");                    // a second copy
        await AddLibraries();
        await using (var db = _db.CreateDbContext())
            await db.Movies.ExecuteUpdateAsync(u => u.SetProperty(m => m.Title, "Heat"));

        var suggestion = Assert.Single(await _renames.GetSuggestionsAsync());

        Assert.True(suggestion.IsBlocked);
        Assert.Equal(@"Heat (1995)\Heat (1995).mkv", suggestion.NewDisplay);
    }

    [Fact]
    public async Task Case_only_renames_work()
    {
        _disk.Create(@"Movies\heat (1995)\heat (1995).mkv");
        await AddLibraries();
        await using (var db = _db.CreateDbContext())
            await db.Movies.ExecuteUpdateAsync(u => u.SetProperty(m => m.Title, "Heat"));

        var result = await _renames.ApplyAsync(await _renames.GetSuggestionsAsync());

        Assert.Equal(1, result.Renamed);
        var dir = new DirectoryInfo(_disk.PathOf("Movies")).GetDirectories().Single();
        Assert.Equal("Heat (1995)", dir.Name);
        Assert.Equal("Heat (1995).mkv", dir.GetFiles().Single().Name);
    }
}
