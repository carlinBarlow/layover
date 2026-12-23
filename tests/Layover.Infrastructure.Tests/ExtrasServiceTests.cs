using Layover.Core;
using Layover.Infrastructure.Library;

namespace Layover.Infrastructure.Tests;

public sealed class ExtrasServiceTests : IDisposable
{
    private readonly TempFolder _disk = new();

    public void Dispose() => _disk.Dispose();

    private static (string Name, string Title, ExtraCategory Category, string? Context)[] Shape(IEnumerable<ExtraInfo> extras) =>
        extras.Select(e => (Path.GetFileName(e.FilePath), e.Title, e.Category, e.Context)).ToArray();

    [Fact]
    public void Movie_in_its_own_folder_gets_suffixed_files_and_extras_folders()
    {
        var movie = _disk.Create(
            @"Movies\Heat (1995)\Heat (1995).mkv",
            @"Movies\Heat (1995)\Heat (1995)-trailer.mkv",
            @"Movies\Heat (1995)\Making of-featurette.mp4",
            @"Movies\Heat (1995)\Behind the Scenes\On set.mkv",
            @"Movies\Heat (1995)\Extras\Heat (1995)-interview.mkv",   // a tag inside Extras says more than the folder
            @"Movies\Heat (1995)\Extras\notes.txt",
            @"Movies\Heat (1995)\Heat (1995).en.srt")[0];

        var extras = ExtrasService.ForMovie(movie, _disk.PathOf("Movies"));

        Assert.Equal(
        [
            ("Heat (1995)-trailer.mkv", "Trailer", ExtraCategory.Trailer, null),
            ("Making of-featurette.mp4", "Making of", ExtraCategory.Featurette, null),
            ("On set.mkv", "On set", ExtraCategory.BehindTheScenes, null),
            ("Heat (1995)-interview.mkv", "Interview", ExtraCategory.Interview, null),
        ], Shape(extras));
    }

    [Fact]
    public void Movie_sharing_a_folder_only_gets_extras_named_after_it()
    {
        var files = _disk.Create(
            @"Movies\Collection\Heat (1995).mkv",
            @"Movies\Collection\Ronin (1998).mkv",
            @"Movies\Collection\Heat (1995)-trailer.mkv",
            @"Movies\Collection\Ronin (1998)-trailer.mkv",
            @"Movies\Collection\Featurettes\Something.mkv");       // can't tell whose, so nobody's

        var extras = ExtrasService.ForMovie(files[0], _disk.PathOf("Movies"));

        Assert.Equal([("Heat (1995)-trailer.mkv", "Trailer", ExtraCategory.Trailer, null)], Shape(extras));
    }

    [Fact]
    public void Loose_movie_in_the_library_root_counts_as_shared()
    {
        var files = _disk.Create(
            @"Movies\Heat (1995).mkv",
            @"Movies\Heat (1995)-trailer.mkv",
            @"Movies\Trailers\Other.mkv");

        var extras = ExtrasService.ForMovie(files[0], _disk.PathOf("Movies"));

        Assert.Equal([("Heat (1995)-trailer.mkv", "Trailer", ExtraCategory.Trailer, null)], Shape(extras));
    }

    [Fact]
    public void Show_gets_its_own_and_each_seasons_extras()
    {
        _disk.Create(
            @"TV\Show\Season 01\Show S01E01.mkv",
            @"TV\Show\Season 01\Deleted Scenes\Alt ending.mkv",
            @"TV\Show\Season 02\Featurettes\Cast_chat.mp4",
            @"TV\Show\Trailers\Show trailer.mkv",
            @"TV\Show\Random\Not an extra.mkv");

        var extras = ExtrasService.ForShow(_disk.PathOf(@"TV\Show"));

        Assert.Equal(
        [
            ("Show trailer.mkv", "Show trailer", ExtraCategory.Trailer, null),
            ("Alt ending.mkv", "Alt ending", ExtraCategory.DeletedScene, "Season 1"),
            ("Cast_chat.mp4", "Cast chat", ExtraCategory.Featurette, "Season 2"),
        ], Shape(extras));
    }

    [Fact]
    public void Missing_folders_give_nothing()
    {
        Assert.Empty(ExtrasService.ForMovie(_disk.PathOf(@"Movies\Gone (2000)\Gone (2000).mkv"), _disk.PathOf("Movies")));
        Assert.Empty(ExtrasService.ForShow(_disk.PathOf(@"TV\Gone")));
    }
}
