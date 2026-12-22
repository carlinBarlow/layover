namespace Layover.Core.Tests;

public class MediaFormatTests
{
    [Fact]
    public void FourCC_reads_the_four_characters()
    {
        // 'h' '2' '6' '4' little endian, as LibVLC reports it
        Assert.Equal("h264", MediaFormat.FourCC(0x34363268));
        Assert.Equal("a52 ", MediaFormat.FourCC(0x20323561));
    }

    [Theory]
    [InlineData("h264", "H.264")]
    [InlineData("hevc", "HEVC")]
    [InlineData("a52 ", "AC3")]
    [InlineData("mp4a", "AAC")]
    [InlineData("dts ", "DTS")]
    [InlineData("mp3 ", "MP3")]
    [InlineData(".mp3", "MP3")]    // VLC's "original fourcc" for MP3 in MP4/MOV
    [InlineData("zzzz", "ZZZZ")]   // unknown: shown as is
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Codec_names(string? fourcc, string? expected) => Assert.Equal(expected, MediaFormat.CodecName(fourcc));

    [Theory]
    [InlineData(3840, 2160, "4K")]
    [InlineData(3840, 1600, "4K")]   // scope 4K
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1920, 800, "1080p")]   // widescreen film, still 1080p
    [InlineData(1280, 720, "720p")]
    [InlineData(1280, 534, "720p")]    // Tears of Steel
    [InlineData(720, 576, "576p")]
    [InlineData(640, 480, "480p")]
    [InlineData(0, 0, null)]
    public void Resolution(int width, int height, string? expected) => Assert.Equal(expected, MediaFormat.Resolution(width, height));

    [Theory]
    [InlineData(1, "Mono")]
    [InlineData(2, "Stereo")]
    [InlineData(5, "5.0")]   // Big Buck Bunny's AC3 track
    [InlineData(6, "5.1")]
    [InlineData(7, "6.1")]
    [InlineData(8, "7.1")]
    [InlineData(3, "3ch")]
    [InlineData(0, null)]
    public void Channels(int channels, string? expected) => Assert.Equal(expected, MediaFormat.Channels(channels));

    [Fact]
    public void Labels_join_what_is_known()
    {
        Assert.Equal("1080p HEVC", MediaFormat.VideoLabel(1920, 1080, "hevc"));
        Assert.Equal("H.264", MediaFormat.VideoLabel(0, 0, "h264"));
        Assert.Equal("AC3 5.1", MediaFormat.AudioLabel("a52 ", 6));
        Assert.Null(MediaFormat.AudioLabel(null, 0));
    }

    [Theory]
    [InlineData("eng", "English")]
    [InlineData("fre", "French")]
    [InlineData("es", "Spanish")]
    [InlineData("und", null)]
    [InlineData(null, null)]
    public void Language_names(string? code, string? expected) => Assert.Equal(expected, MediaFormat.LanguageName(code));

    [Fact]
    public void Audio_track_names()
    {
        // VLC's own description repeats the codec ("AC3 5.1 @ 640 Kbps"), so it is dropped
        Assert.Equal("English · AC3 5.1", MediaFormat.AudioTrackName("eng", "AC3 5.1 @ 640 Kbps", "a52 ", 6, 1));
        Assert.Equal("Commentary · AAC Stereo", MediaFormat.AudioTrackName(null, "Commentary", "mp4a", 2, 2));
        Assert.Equal("Track 3", MediaFormat.AudioTrackName(null, null, null, 0, 3));
    }

    [Fact]
    public void Subtitle_track_names()
    {
        Assert.Equal("French", MediaFormat.SubtitleTrackName("fre", null, false, 1));
        Assert.Equal("English · SDH", MediaFormat.SubtitleTrackName("eng", "SDH", false, 1));
        Assert.Equal("Spanish · External", MediaFormat.SubtitleTrackName("es", null, true, 1));
        Assert.Equal("English", MediaFormat.SubtitleTrackName("eng", "English", false, 1));   // no "English · English"
        Assert.Equal("Signs", MediaFormat.SubtitleTrackName(null, "Signs", false, 1));
        Assert.Equal("Track 4", MediaFormat.SubtitleTrackName("und", null, false, 4));
    }

    [Fact]
    public void Repeated_names_get_numbers()
    {
        Assert.Equal(["French", "English", "French (2)", "French (3)"],
                     MediaFormat.Disambiguate(["French", "English", "French", "French"]));
    }
}
