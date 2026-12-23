using Layover.Core.Models;

namespace Layover.Core.Tests;

public class RenamingTests
{
    private const string Root = @"D:\Movies";

    [Theory]
    [InlineData("Mission: Impossible", "Mission - Impossible")]
    [InlineData("Face/Off", "Face-Off")]
    [InlineData("What If...?", "What If")]
    [InlineData("  Spaced   Out  ", "Spaced Out")]
    [InlineData("Re:Zero", "Re-Zero")]
    [InlineData("\"Quoted\" <Title>|*", "Quoted Title")]
    public void Safe_names_have_no_forbidden_characters(string title, string expected) =>
        Assert.Equal(expected, Renaming.SafeName(title));

    [Fact]
    public void Movie_and_episode_names_follow_the_guide()
    {
        Assert.Equal("Heat (1995)", Renaming.MovieName("Heat", 1995));
        Assert.Equal("Heat", Renaming.MovieName("Heat", null));
        Assert.Equal("Show S01E02", Renaming.EpisodeName("Show", 1, 2));
        Assert.Equal("Show S10E120", Renaming.EpisodeName("Show", 10, 120));
        Assert.Equal("Show S01E02-E03", Renaming.EpisodeName("Show", 1, 2, 3));
        Assert.Equal("Show S01E02", Renaming.EpisodeName("Show", 1, 2, 2));
    }

    [Fact]
    public void Movie_alone_in_its_folder_renames_the_folder_and_file()
    {
        var path = @"D:\Movies\heat.1995.1080p\Heat.1995.1080p.BluRay.mkv";
        var s = Renaming.ForMovie(7, path, Root, "Heat", 1995, [path], videosInFolder: 1)!;

        Assert.Equal(new FileMove(@"D:\Movies\heat.1995.1080p", @"D:\Movies\Heat (1995)"), s.FolderMove);
        Assert.Equal(@"D:\Movies\Heat (1995)\Heat (1995).mkv", s.NewPath);
        Assert.Equal(@"heat.1995.1080p\Heat.1995.1080p.BluRay.mkv", s.OldDisplay);
        Assert.Equal(@"Heat (1995)\Heat (1995).mkv", s.NewDisplay);
        Assert.Equal(@"D:\Movies\Heat (1995)\Heat.1995.1080p.BluRay.mkv", s.AfterFolderMove(path));
        Assert.Equal((MediaKind.Movie, 7), (s.Kind, s.Id));
    }

    [Fact]
    public void Movie_in_a_nested_folder_keeps_its_parent()
    {
        var path = @"D:\Movies\Action\heat\heat.mkv";
        var s = Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], 1)!;
        Assert.Equal(@"D:\Movies\Action\Heat (1995)", s.FolderMove!.To);
        Assert.Equal(@"D:\Movies\Action\Heat (1995)\Heat (1995).mkv", s.NewPath);
    }

    [Fact]
    public void Folder_already_right_only_renames_the_file()
    {
        var path = @"D:\Movies\Heat (1995)\heat-1080p.mkv";
        var s = Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], 1)!;
        Assert.Null(s.FolderMove);
        Assert.Equal(@"D:\Movies\Heat (1995)\Heat (1995).mkv", s.NewPath);
    }

    [Fact]
    public void File_already_right_in_a_wrong_folder_only_renames_the_folder()
    {
        var path = @"D:\Movies\heat\Heat (1995).mkv";
        var s = Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], 1)!;
        Assert.NotNull(s.FolderMove);
        Assert.Equal(s.NewPath, s.AfterFolderMove(path));
    }

    [Fact]
    public void Movie_that_follows_the_guide_gets_no_suggestion()
    {
        var path = @"D:\Movies\Heat (1995)\Heat (1995).mkv";
        Assert.Null(Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], 1));
    }

    [Fact]
    public void Case_only_difference_is_still_a_rename()
    {
        var path = @"D:\Movies\Heat (1995)\heat (1995).mkv";
        Assert.NotNull(Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], 1));
    }

    [Fact]
    public void Loose_movie_moves_into_a_folder_of_its_own()
    {
        var path = @"D:\Movies\Tears.of.Steel.2012.720p.WEB.x264.mov";
        var subs = new[] { @"D:\Movies\Tears.of.Steel.2012.720p.WEB.x264.en.srt", @"D:\Movies\Tears.of.Steel.2012.720p.WEB.x264.es.srt" };
        var s = Renaming.ForMovie(1, path, Root, "Tears of Steel", 2012, [path, .. subs, @"D:\Movies\Other.mkv"], videosInFolder: 2)!;

        Assert.Null(s.FolderMove);
        Assert.Equal(@"D:\Movies\Tears of Steel (2012)\Tears of Steel (2012).mov", s.NewPath);
        Assert.Equal(
        [
            new FileMove(subs[0], @"D:\Movies\Tears of Steel (2012)\Tears of Steel (2012).en.srt"),
            new FileMove(subs[1], @"D:\Movies\Tears of Steel (2012)\Tears of Steel (2012).es.srt"),
        ], s.Companions);
        Assert.Equal("Also renames 2 files named after it", s.CompanionText);
    }

    [Fact]
    public void Movie_sharing_a_folder_moves_into_its_own_folder_there()
    {
        var path = @"D:\Movies\Michael Mann\Heat.mkv";
        var s = Renaming.ForMovie(1, path, Root, "Heat", 1995, [path], videosInFolder: 3)!;
        Assert.Null(s.FolderMove);
        Assert.Equal(@"D:\Movies\Michael Mann\Heat (1995)\Heat (1995).mkv", s.NewPath);
    }

    [Fact]
    public void Subtitles_and_suffixed_extras_named_after_the_movie_come_along()
    {
        var dir = @"D:\Movies\heat";
        var path = $@"{dir}\heat.mkv";
        string[] files =
        [
            path, $@"{dir}\heat.srt", $@"{dir}\heat.en.forced.srt", $@"{dir}\heat.idx", $@"{dir}\heat.sub",
            $@"{dir}\heat-trailer.mkv", $@"{dir}\heat - featurette.mp4",
            $@"{dir}\heatwave.srt", $@"{dir}\poster.jpg", $@"{dir}\other-trailer.mkv",
        ];
        var s = Renaming.ForMovie(1, path, Root, "Heat", 1995, files, 1)!;
        var to = s.Companions.Select(c => Path.GetFileName(c.To)).ToArray();
        Assert.Equal(["Heat (1995).srt", "Heat (1995).en.forced.srt", "Heat (1995).idx", "Heat (1995).sub",
                      "Heat (1995)-trailer.mkv", "Heat (1995) - featurette.mp4"], to);
        Assert.All(s.Companions, c => Assert.StartsWith(@"D:\Movies\Heat (1995)\", c.To));
    }

    [Fact]
    public void Episode_is_renamed_in_its_own_folder_with_its_subtitles()
    {
        var dir = @"D:\TV\The Show\Season 1";
        var path = $@"{dir}\the.show.s01e02.720p.mkv";
        var s = Renaming.ForEpisode(40, path, @"D:\TV", "The Show", 1, 2, null, [path, $@"{dir}\the.show.s01e02.720p.en.srt"])!;
        Assert.Equal($@"{dir}\The Show S01E02.mkv", s.NewPath);
        Assert.Equal([new FileMove($@"{dir}\the.show.s01e02.720p.en.srt", $@"{dir}\The Show S01E02.en.srt")], s.Companions);
        Assert.Null(s.FolderMove);
        Assert.Equal(MediaKind.Episode, s.Kind);
        Assert.Equal(@"The Show\Season 1\The Show S01E02.mkv", s.NewDisplay);
    }

    [Fact]
    public void Multi_episode_files_keep_the_range()
    {
        var path = @"D:\TV\Show\Season 01\Show - 1x02-03.mov";
        Assert.Equal(@"D:\TV\Show\Season 01\Show S01E02-E03.mov",
                     Renaming.ForEpisode(1, path, @"D:\TV", "Show", 1, 2, 3, [path])!.NewPath);
    }

    [Fact]
    public void Episode_that_follows_the_guide_gets_no_suggestion()
    {
        var path = @"D:\TV\Show\Season 01\Show S01E02.mkv";
        Assert.Null(Renaming.ForEpisode(1, path, @"D:\TV", "Show", 1, 2, null, [path]));
    }
}
