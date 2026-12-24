namespace Layover.Core.Tests;

public class LibraryDeletionTests
{
    private const string Root = @"D:\Movies";

    [Fact]
    public void A_movie_in_its_own_folder_goes_with_the_folder()
    {
        var plan = LibraryDeletion.ForMovie(@"D:\Movies\Heat (1995)\Heat (1995).mkv", Root,
            [@"D:\Movies\Heat (1995)\Heat (1995).mkv", @"D:\Movies\Heat (1995)\poster.jpg"], videosInFolder: 1, otherTitlesInside: false);

        Assert.True(plan.IsFolder);
        Assert.Equal([@"D:\Movies\Heat (1995)"], plan.Paths);
    }

    [Fact]
    public void A_loose_movie_goes_with_its_subtitles_and_extras_only()
    {
        string[] files =
        [
            @"D:\Movies\Heat.1995.mkv", @"D:\Movies\Heat.1995.en.srt", @"D:\Movies\Heat.1995-trailer.mkv",
            @"D:\Movies\Heatwave.2020.mkv", @"D:\Movies\Heatwave.2020.en.srt", @"D:\Movies\notes.txt",
        ];

        var plan = LibraryDeletion.ForMovie(files[0], Root, files, videosInFolder: 2, otherTitlesInside: false);

        Assert.False(plan.IsFolder);
        Assert.Equal([@"D:\Movies\Heat.1995.mkv", @"D:\Movies\Heat.1995.en.srt", @"D:\Movies\Heat.1995-trailer.mkv"], plan.Paths);
    }

    [Fact]
    public void A_movie_sharing_its_folder_leaves_the_folder()
    {
        string[] files = [@"D:\Movies\Nolan\Inception.mkv", @"D:\Movies\Nolan\Tenet.mkv"];

        var plan = LibraryDeletion.ForMovie(files[0], Root, files, videosInFolder: 2, otherTitlesInside: false);

        Assert.Equal([@"D:\Movies\Nolan\Inception.mkv"], plan.Paths);
    }

    [Fact]
    public void A_folder_holding_another_title_further_down_is_never_deleted_whole()
    {
        string[] files = [@"D:\Movies\Alien (1979)\Alien (1979).mkv"];   // and "Aliens (1986)" in a subfolder

        var plan = LibraryDeletion.ForMovie(files[0], Root, files, videosInFolder: 1, otherTitlesInside: true);

        Assert.False(plan.IsFolder);
        Assert.Equal(files, plan.Paths);
    }

    [Fact]
    public void A_show_goes_with_its_folder()
    {
        var plan = LibraryDeletion.ForSeries(@"D:\TV\Frieren (2023)\", @"D:\TV", otherTitlesInside: false);

        Assert.NotNull(plan);
        Assert.Equal([@"D:\TV\Frieren (2023)"], plan.Paths);
    }

    [Theory]
    [InlineData(@"D:\TV", @"D:\TV", false)]          // the library itself
    [InlineData(@"D:\TV\", @"D:\TV", false)]
    [InlineData(@"E:\Other\Show", @"D:\TV", false)]  // outside it
    [InlineData(@"D:\TV2\Show", @"D:\TV", false)]    // a sibling that only starts the same
    [InlineData(@"D:\TV\Show", @"D:\TV", true)]
    public void A_show_folder_must_be_inside_its_library(string folder, string root, bool deletable) =>
        Assert.Equal(deletable, LibraryDeletion.ForSeries(folder, root, otherTitlesInside: false) is not null);

    [Fact]
    public void A_show_folder_holding_other_titles_is_refused() =>
        Assert.Null(LibraryDeletion.ForSeries(@"D:\TV\Anime", @"D:\TV", otherTitlesInside: true));

    [Theory]
    [InlineData(@"D:\M", @"D:\", true)]               // a drive root keeps its separator
    [InlineData(@"D:\", @"D:\", false)]
    [InlineData(@"D:\Movies\Heat", @"D:\Movies", true)]
    [InlineData(@"d:\movies\heat", @"D:\Movies\", true)]
    [InlineData(@"D:\MoviesOld\Heat", @"D:\Movies", false)]
    public void Strictly_inside(string path, string folder, bool expected) =>
        Assert.Equal(expected, LibraryDeletion.IsStrictlyInside(path, folder));
}
