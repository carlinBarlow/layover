using Layover.Core.Parsing;

namespace Layover.Core.Tests;

public class SubtitleMatchingTests
{
    private const string Dir = @"D:\Media\Movies\Movie (2010)";
    private static readonly string Video = Path.Combine(Dir, "Movie (2010).mkv");

    [Theory]
    [InlineData("Movie (2010).en.srt", "en", false, false)]
    [InlineData("Movie (2010).eng.srt", "en", false, false)]
    [InlineData("Movie (2010).English.srt", "en", false, false)]
    [InlineData("Movie (2010).es.forced.srt", "es", true, false)]
    [InlineData("Movie (2010).English.SDH.srt", "en", false, true)]
    [InlineData("Movie (2010).en.cc.srt", "en", false, true)]
    [InlineData("Movie (2010).en.hi.srt", "en", false, true)]   // "hi" is hearing impaired, not Hindi
    [InlineData("Movie (2010).fre.ass", "fr", false, false)]
    [InlineData("Movie (2010).pt-BR.vtt", "pt", false, false)]
    [InlineData("Movie (2010).srt", null, false, false)]        // same name, no tags
    [InlineData("MOVIE (2010).EN.SRT", "en", false, false)]     // case insensitive
    [InlineData("Movie (2010).1.srt", null, false, false)]      // unknown tag is ignored
    public void Reads_language_and_flags(string subtitleName, string? language, bool forced, bool sdh)
    {
        var info = SubtitleFinder.Match(Video, Path.Combine(Dir, subtitleName));

        Assert.NotNull(info);
        Assert.Equal(language, info.Language);
        Assert.Equal(forced, info.Forced);
        Assert.Equal(sdh, info.Sdh);
    }

    [Theory]
    [InlineData("Other Movie (2011).en.srt")]   // belongs to a different video
    [InlineData("Movie (2010) extra.en.srt")]   // prefix must be followed by a dot
    [InlineData("Movie (2010).en.txt")]         // not a subtitle extension
    [InlineData("Movie (2010).nfo")]
    public void Ignores_unrelated_files(string fileName)
    {
        Assert.Null(SubtitleFinder.Match(Video, Path.Combine(Dir, fileName)));
    }

    [Fact]
    public void FindSidecars_picks_only_this_videos_subtitles()
    {
        var files = new[] { "Movie (2010).mkv", "Movie (2010).en.srt", "Movie (2010).es.forced.srt", "poster.jpg", "Other.en.srt" }
            .Select(f => Path.Combine(Dir, f));

        var subs = SubtitleFinder.FindSidecars(Video, files);

        Assert.Equal(["en", "es"], subs.Select(s => s.Language));
    }

    [Fact]
    public void FindSidecars_skips_sub_when_idx_exists()
    {
        var files = new[] { "Movie (2010).en.idx", "Movie (2010).en.sub" }.Select(f => Path.Combine(Dir, f));

        var subs = SubtitleFinder.FindSidecars(Video, files);

        Assert.Single(subs);
        Assert.EndsWith(".idx", subs[0].Path);
    }

    [Fact]
    public void FindSidecars_works_for_test_library_loose_file()
    {
        const string movies = @"F:\01 TestMedia\Movies";
        var video = Path.Combine(movies, "Tears.of.Steel.2012.720p.WEB.x264.mov");
        var files = new[]
        {
            "Tears.of.Steel.2012.720p.WEB.x264.mov",
            "Tears.of.Steel.2012.720p.WEB.x264.en.srt",
            "Tears.of.Steel.2012.720p.WEB.x264.es.srt",
        }.Select(f => Path.Combine(movies, f));

        var subs = SubtitleFinder.FindSidecars(video, files);

        Assert.Equal(["en", "es"], subs.Select(s => s.Language));
    }
}
