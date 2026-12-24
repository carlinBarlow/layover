using System.Text.RegularExpressions;
using Layover.Core.Downloads;

namespace Layover.Core.Tests;

public class DownloadLanguagesTests
{
    // ------------------------------------------------------------------ hints from release names

    [Theory]
    [InlineData("[SubsPlease] Sousou no Frieren - 01 (1080p) [VOSTFR]", "French subtitles")]
    [InlineData("Frieren.S01E01.1080p.WEB.H264.VOSTFR-Team", "French subtitles")]
    [InlineData("Some.Drama.S01E01.1080p.WEB-DL.KORSUB", "Korean subtitles")]
    [InlineData("[Team] Show - 01 [1080p][CHS&ENG]", "Chinese subtitles")]
    [InlineData("[Team] Show - 01 [1080p][CHS&ENG]", "English subtitles")]
    [InlineData("[Team] Show - 01 [简繁中英]", "English subtitles")]
    [InlineData("Show S01 1080p BluRay Dual Audio x265", "Dual audio")]
    [InlineData("Show.S01.MULTi.1080p.WEB", "Dual audio")]
    [InlineData("Show.S01E01.English.Dubbed.1080p", "English dub")]
    [InlineData("Show.S01E01.1080p.ENG.SUBS", "English subtitles")]
    [InlineData("Movie.2023.KOREAN.1080p.WEB-DL", "Korean audio")]
    public void Release_names_give_plain_language_hints(string title, string hint) =>
        Assert.Contains(hint, ReleaseLanguageHints.Hints(title));

    [Theory]
    [InlineData("Show.S01E01.1080p.WEB.4GB.x264")]        // a size, not the Chinese GB tag
    [InlineData("Show.S01.MULTi-SUBS.1080p.WEB")]         // many subtitles, one audio track
    [InlineData("Show.S01E01.Multiple.Subtitle.1080p")]
    [InlineData("Sousou no Frieren S01E01 1080p WEB")]
    public void Names_without_the_tag_get_no_false_hints(string title)
    {
        var hints = ReleaseLanguageHints.Hints(title);
        Assert.DoesNotContain("Chinese subtitles", hints);
        Assert.DoesNotContain("Dual audio", hints);
    }

    [Fact]
    public void Kor_inside_korsub_is_not_korean_audio() =>
        Assert.DoesNotContain("Korean audio", ReleaseLanguageHints.Hints("Drama.S01E01.KORSUB.1080p"));

    // ------------------------------------------------------------------ formats and profiles

    private static bool Applies(LanguageFormat format, string title) =>
        format.Conditions.All(c => Regex.IsMatch(title, c.Regex, RegexOptions.IgnoreCase) != c.Negate);

    private static int Score(string language, DownloadAudio audio, string? sub, string title)
    {
        var profile = LanguageRules.Profile(language, audio, sub);
        return LanguageRules.Formats(sub).Where(f => Applies(f, title)).Sum(f => profile.Scores.GetValueOrDefault(f.Name));
    }

    [Fact]
    public void Every_format_and_profile_is_recognised_as_ours()
    {
        Assert.All(LanguageRules.Formats("en"), f => Assert.True(LanguageRules.IsOurs(f.Name)));
        Assert.All(LanguageRules.ProfileLanguages, l => Assert.True(LanguageRules.IsOurs(LanguageRules.ProfileName(l))));
        Assert.False(LanguageRules.IsOurs("HD-1080p"));
        Assert.False(LanguageRules.IsOurs("Layover"));
    }

    [Fact]
    public void Profiles_are_named_by_language() =>
        Assert.Equal(["Layover Japanese", "Layover Korean", "Layover Chinese"], LanguageRules.ProfileLanguages.Select(LanguageRules.ProfileName));

    [Fact]
    public void An_anime_release_with_only_french_subtitles_is_refused() =>
        Assert.True(Score("ja", DownloadAudio.Original, "en", "[Team] Frieren - 01 VOSTFR 1080p") < 0);

    [Fact]
    public void A_release_with_english_subtitles_is_preferred() =>
        Assert.Equal(LanguageRules.SubtitleBonus, Score("ja", DownloadAudio.Original, "en", "[Team] Frieren - 01 [1080p][ENG SUB]"));

    [Fact]
    public void Chinese_and_english_subtitles_together_are_fine() =>
        Assert.Equal(LanguageRules.SubtitleBonus, Score("zh", DownloadAudio.Original, "en", "[Team] Show - 01 [1080p][CHS&ENG]"));

    [Fact]
    public void Chinese_subtitles_alone_are_refused_when_english_is_wanted() =>
        Assert.True(Score("zh", DownloadAudio.Original, "en", "[Team] Show - 01 [1080p][CHS]") < 0);

    [Fact]
    public void An_untagged_release_is_neither_rewarded_nor_refused() =>
        Assert.Equal(0, Score("ko", DownloadAudio.Original, "en", "Drama.S01E01.1080p.WEB-DL.H264"));

    [Fact]
    public void With_original_audio_an_english_dub_is_refused_and_dual_audio_is_welcome()
    {
        Assert.True(Score("ja", DownloadAudio.Original, null, "Show.S01E01.English.Dubbed.1080p") < 0);
        Assert.True(Score("ja", DownloadAudio.Original, null, "Show S01 1080p Dual Audio") > 0);
    }

    [Fact]
    public void With_english_audio_a_dub_is_preferred_and_the_original_language_is_not_refused()
    {
        Assert.Equal(LanguageRules.Bonus, Score("ja", DownloadAudio.English, null, "Show.S01E01.English.Dubbed.1080p"));
        Assert.Equal(0, Score("ja", DownloadAudio.English, null, "Show.S01E01.JAPANESE.1080p"));
        Assert.True(Score("ja", DownloadAudio.English, null, "Show.S01E01.FRENCH.1080p") < 0);
    }

    [Fact]
    public void A_multi_release_is_not_counted_as_a_dub() =>
        Assert.True(Score("ja", DownloadAudio.Original, null, "Show.S01.MULTi.FRENCH.1080p") > 0);

    [Fact]
    public void Any_audio_and_no_subtitles_score_nothing()
    {
        var profile = LanguageRules.Profile("ko", DownloadAudio.Any, null);
        Assert.Empty(profile.Scores);
        Assert.DoesNotContain(LanguageRules.Formats(null), f => f.Name == LanguageRules.WantedSubtitlesFormat);
    }

    [Fact]
    public void Every_scored_format_exists()
    {
        var names = LanguageRules.Formats("en").Select(f => f.Name).ToHashSet();
        Assert.All(LanguageRules.Profile("zh", DownloadAudio.Original, "en").Scores.Keys, n => Assert.Contains(n, names));
    }

    // ------------------------------------------------------------------ defaults per title

    [Theory]
    [InlineData("ja", "ja")]
    [InlineData("ko", "ko")]
    [InlineData("zh", "zh")]
    [InlineData("cn", "zh")]      // TMDB's Cantonese
    [InlineData("en", null)]
    [InlineData("fr", null)]
    [InlineData(null, null)]
    public void The_profile_language_follows_the_original_language(string? original, string? expected) =>
        Assert.Equal(expected, DownloadLanguage.ProfileLanguage(original));

    [Theory]
    [InlineData("ja", true, true)]
    [InlineData("ja", false, false)]   // a Japanese drama
    [InlineData("zh", true, false)]    // Chinese animation numbers episodes like other shows
    [InlineData("ko", true, false)]
    public void Only_japanese_animation_uses_sonarrs_anime_type(string original, bool animation, bool expected) =>
        Assert.Equal(expected, DownloadLanguage.UseAnimeType(original, animation));

    [Fact]
    public void The_profile_is_described_in_words()
    {
        Assert.Equal("Korean audio, English subtitles", DownloadLanguage.Describe("ko", DownloadAudio.Original, "en"));
        Assert.Equal("English audio", DownloadLanguage.Describe("ja", DownloadAudio.English, null));
        Assert.Equal("Any audio and subtitles", DownloadLanguage.Describe("zh", DownloadAudio.Any, null));
    }

    // ------------------------------------------------------------------ the check after import

    [Fact]
    public void French_subtitles_on_japanese_audio_are_missing_english() =>
        Assert.Equal(["English subtitles"], LanguageCheck.Missing(["jpn"], ["fre"], DownloadAudio.Original, "en", "ja"));

    [Fact]
    public void English_subtitles_from_a_file_next_to_the_video_count() =>
        Assert.Empty(LanguageCheck.Missing(["jpn"], ["fre", "en"], DownloadAudio.Original, "en", "ja"));

    [Fact]
    public void A_dub_without_the_original_audio_is_reported() =>
        Assert.Equal(["Korean audio"], LanguageCheck.Missing(["eng"], ["eng"], DownloadAudio.Original, "en", "ko"));

    [Fact]
    public void Subtitles_are_not_needed_when_the_audio_is_already_in_that_language() =>
        Assert.Empty(LanguageCheck.Missing(["eng"], [], DownloadAudio.English, "en", "ja"));

    [Fact]
    public void No_subtitles_at_all_is_reported() =>
        Assert.Equal(["English subtitles"], LanguageCheck.Missing(["kor"], [], DownloadAudio.Original, "en", "ko"));

    [Fact]
    public void Tracks_without_languages_stay_quiet()
    {
        Assert.Empty(LanguageCheck.Missing([null], [], DownloadAudio.Original, "en", "ja"));
        Assert.Empty(LanguageCheck.Missing(["jpn"], [null], DownloadAudio.Original, "en", "ja"));
        Assert.Empty(LanguageCheck.Missing([], [], DownloadAudio.Original, "en", "ja"));
    }

    [Fact]
    public void Nothing_is_checked_with_any_audio_and_no_subtitle_language() =>
        Assert.Empty(LanguageCheck.Missing(["fre"], ["fre"], DownloadAudio.Any, null, "ja"));

    [Fact]
    public void The_notice_says_what_is_missing() =>
        Assert.Equal("Frieren S01E01 arrived without Japanese audio or English subtitles",
            LanguageCheck.Notice("Frieren S01E01", ["Japanese audio", "English subtitles"]));
}
