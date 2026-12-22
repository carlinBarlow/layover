namespace Layover.Core.Tests;

public class TrackChooserTests
{
    private static TrackCandidate Track(int id, string? lang, string? desc = null) => TrackCandidate.Embedded(id, lang, desc);
    private static TrackCandidate File(int id, string? lang, bool forced = false, bool sdh = false) =>
        new(id, lang, null, IsExternal: true, IsForced: forced, IsSdh: sdh);

    // ------------------------------------------------------------------ audio

    [Fact]
    public void Audio_picks_the_preferred_language_in_any_spelling()
    {
        TrackCandidate[] tracks = [Track(1, "jpn"), Track(2, "eng"), Track(3, "fre")];
        Assert.Equal(2, TrackChooser.Audio(tracks, "en"));
        Assert.Equal(3, TrackChooser.Audio(tracks, "fr"));
        Assert.Equal(1, TrackChooser.Audio(tracks, "Japanese"));
    }

    [Fact]
    public void Audio_keeps_the_file_default_without_a_match_or_a_preference()
    {
        TrackCandidate[] tracks = [Track(1, "jpn"), Track(2, "eng")];
        Assert.Null(TrackChooser.Audio(tracks, "de"));
        Assert.Null(TrackChooser.Audio(tracks, null));
        Assert.Null(TrackChooser.Audio([], "en"));
    }

    [Fact]
    public void Audio_passes_over_a_commentary_track()
    {
        TrackCandidate[] tracks = [Track(1, "eng", "Director's Commentary"), Track(2, "eng", "Main")];
        Assert.Equal(2, TrackChooser.Audio(tracks, "en"));
    }

    [Fact]
    public void Audio_falls_back_to_the_track_title_when_the_language_is_missing()
    {
        TrackCandidate[] tracks = [Track(1, "und", "Japanese"), Track(2, null, "English")];
        Assert.Equal(2, TrackChooser.Audio(tracks, "en"));
    }

    // ------------------------------------------------------------------ subtitles

    [Fact]
    public void Subtitles_are_off_without_a_preference()
    {
        TrackCandidate[] subs = [Track(2, "eng"), Track(3, "spa")];
        Assert.Equal(TrackChooser.Off, TrackChooser.Subtitle(subs, null, "en"));
    }

    [Fact]
    public void Without_a_preference_forced_subtitles_in_the_spoken_language_still_show()
    {
        TrackCandidate[] subs = [Track(2, "eng"), Track(3, "eng", "Forced"), Track(4, "fre", "Forced")];
        Assert.Equal(3, TrackChooser.Subtitle(subs, null, "eng"));
        Assert.Equal(4, TrackChooser.Subtitle(subs, null, "fr"));
        Assert.Equal(TrackChooser.Off, TrackChooser.Subtitle(subs, null, "de"));
        Assert.Equal(TrackChooser.Off, TrackChooser.Subtitle(subs, null, null));
    }

    [Fact]
    public void A_preferred_language_picks_full_subtitles_over_SDH_over_forced()
    {
        Assert.Equal(4, TrackChooser.Subtitle([Track(2, "eng", "Forced"), Track(3, "eng", "SDH"), Track(4, "eng")], "en", "en"));
        Assert.Equal(3, TrackChooser.Subtitle([Track(2, "eng", "Forced"), Track(3, "eng", "SDH")], "en", "en"));
        Assert.Equal(2, TrackChooser.Subtitle([Track(2, "eng", "Forced"), Track(3, "spa")], "en", "ja"));
    }

    [Fact]
    public void A_file_next_to_the_video_beats_an_embedded_track_of_the_same_kind()
    {
        Assert.Equal(9, TrackChooser.Subtitle([Track(2, "eng"), File(9, "en")], "en", "ja"));
        Assert.Equal(2, TrackChooser.Subtitle([Track(2, "eng"), File(9, "en", sdh: true)], "en", "ja"));
    }

    [Fact]
    public void Nothing_in_the_preferred_language_falls_back_to_forced_then_off()
    {
        TrackCandidate[] subs = [Track(2, "spa"), File(3, "en", forced: true)];
        Assert.Equal(3, TrackChooser.Subtitle(subs, "de", "en"));
        Assert.Equal(TrackChooser.Off, TrackChooser.Subtitle([Track(2, "spa")], "de", "en"));
    }

    [Fact]
    public void Subtitles_with_no_tracks_are_off()
    {
        Assert.Equal(TrackChooser.Off, TrackChooser.Subtitle([], "en", "en"));
    }

    // ------------------------------------------------------------------ flags from track titles

    [Theory]
    [InlineData("Forced", true)]
    [InlineData("English (forced)", true)]
    [InlineData("Foreign parts only", true)]
    [InlineData("Enforcer commentary", false)]
    [InlineData(null, false)]
    public void Forced_is_read_from_the_title(string? description, bool expected) =>
        Assert.Equal(expected, TrackChooser.LooksForced(description));

    [Theory]
    [InlineData("SDH", true)]
    [InlineData("English CC", true)]
    [InlineData("Hearing Impaired", true)]
    [InlineData("English [HI]", true)]
    [InlineData("Chinese (Traditional)", false)]
    [InlineData("chi", false)]
    [InlineData(null, false)]
    public void SDH_is_read_from_the_title(string? description, bool expected) =>
        Assert.Equal(expected, TrackChooser.LooksSdh(description));
}
