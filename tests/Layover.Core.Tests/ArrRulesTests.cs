using Layover.Core.Downloads;

namespace Layover.Core.Tests;

public class ArrRulesTests
{
    [Theory]
    [InlineData("localhost:7878", "http://localhost:7878")]
    [InlineData("http://localhost:7878/", "http://localhost:7878")]
    [InlineData("  http://127.0.0.1:8989  ", "http://127.0.0.1:8989")]
    [InlineData("http://localhost:7878/api/v3", "http://localhost:7878")]
    [InlineData("http://localhost:7878/api/v3/", "http://localhost:7878")]
    [InlineData("https://nas.local/radarr", "https://nas.local/radarr")]         // a URL base set in Radarr
    [InlineData("http://nas.local/radarr/api", "http://nas.local/radarr")]
    public void NormalizeUrl_tidies_typed_addresses(string typed, string expected) =>
        Assert.Equal(expected, ArrRules.NormalizeUrl(typed));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ftp://localhost:7878")]
    [InlineData("http://")]
    public void NormalizeUrl_rejects_unusable_addresses(string? typed) => Assert.Null(ArrRules.NormalizeUrl(typed));

    [Theory]
    [InlineData(SeasonChoice.All, new[] { 1, 2, 3 })]
    [InlineData(SeasonChoice.First, new[] { 1 })]
    [InlineData(SeasonChoice.Latest, new[] { 3 })]
    public void Season_choices_leave_out_specials(SeasonChoice choice, int[] expected) =>
        Assert.Equal(expected, ArrRules.SeasonsToMonitor([0, 1, 2, 3], choice).Order());

    [Fact]
    public void Picked_seasons_can_include_specials_but_not_unknown_seasons() =>
        Assert.Equal([0, 2], ArrRules.SeasonsToMonitor([0, 1, 2, 3], SeasonChoice.Picked, [2, 0, 9]).Order());

    [Fact]
    public void A_show_with_only_specials_has_nothing_to_monitor_by_default() =>
        Assert.Empty(ArrRules.SeasonsToMonitor([0], SeasonChoice.All));

    [Fact]
    public void PickProfile_keeps_the_saved_one()
    {
        ArrProfile[] profiles = [new(1, "Any"), new(4, "HD-1080p"), new(6, "Ultra-HD")];
        Assert.Equal(6, ArrRules.PickProfile(profiles, 6)!.Id);
    }

    [Fact]
    public void PickProfile_prefers_1080p_when_the_saved_one_is_gone()
    {
        ArrProfile[] profiles = [new(1, "Any"), new(4, "HD-1080p"), new(6, "Ultra-HD")];
        Assert.Equal(4, ArrRules.PickProfile(profiles, 99)!.Id);
        Assert.Equal(4, ArrRules.PickProfile(profiles, null)!.Id);
        Assert.Equal(1, ArrRules.PickProfile([new(1, "Any"), new(2, "SD")], null)!.Id);
        Assert.Null(ArrRules.PickProfile([], null));
    }

    [Fact]
    public void PickRootFolder_prefers_a_layover_library()
    {
        ArrRootFolder[] roots = [new(@"D:\Downloads\Movies", null), new(@"F:\Media\Movies\", null)];
        Assert.Equal(@"F:\Media\Movies\", ArrRules.PickRootFolder(roots, null, [@"F:\Media\Movies"])!.Path);
        Assert.Equal(@"D:\Downloads\Movies", ArrRules.PickRootFolder(roots, null, [@"E:\Other"])!.Path);
        Assert.Equal(@"D:\Downloads\Movies", ArrRules.PickRootFolder(roots, @"d:\downloads\movies\", [@"F:\Media\Movies"])!.Path);
    }

    [Theory]
    [InlineData(@"F:\Movies", true)]
    [InlineData(@"F:\Movies\", true)]
    [InlineData(@"f:\movies\New", true)]
    [InlineData(@"F:\Movies Old", false)]   // a sibling with the same start isn't inside
    [InlineData(@"G:\Movies", false)]
    public void IsInsideAny_matches_whole_folders(string path, bool expected) =>
        Assert.Equal(expected, ArrRules.IsInsideAny(path, [@"F:\Movies"]));

    [Fact]
    public void A_drive_root_library_contains_everything_on_it() =>
        Assert.True(ArrRules.IsInsideAny(@"F:\Movies", [@"F:\"]));

    [Theory]
    [InlineData("{Movie CleanTitle} ({Release Year}) {tmdb-{TmdbId}}", true)]
    [InlineData("{Series TitleYear} [tmdbid-{TmdbId}]", true)]
    [InlineData("{Movie Title} ({Release Year})", false)]
    [InlineData("{Series TitleYear} {tvdb-{TvdbId}}", false)]
    [InlineData(null, false)]
    public void Folder_format_check_looks_for_the_tmdb_id(string? format, bool expected) =>
        Assert.Equal(expected, ArrRules.FolderFormatHasTmdbId(format));

    [Fact]
    public void Suggested_formats_carry_the_tmdb_id()
    {
        Assert.True(ArrRules.FolderFormatHasTmdbId(ArrRules.SuggestedFolderFormat(ArrApp.Radarr)));
        Assert.True(ArrRules.FolderFormatHasTmdbId(ArrRules.SuggestedFolderFormat(ArrApp.Sonarr)));
    }

    [Fact]
    public void Suggested_folder_names_are_read_back_by_the_parser()
    {
        // What Radarr writes with the suggested format, and Sonarr's show folders
        Assert.Equal(27205, Parsing.MediaNameParser.ParseMovie("Inception (2010) {tmdb-27205}").TmdbId);
        Assert.Equal(1396, Parsing.MediaNameParser.ParseMovie("Breaking Bad (2008) {tmdb-1396}").TmdbId);
    }

    [Theory]
    [InlineData(RequestState.NotRequested, 0, "Download")]
    [InlineData(RequestState.Requested, 0, "Requested")]
    [InlineData(RequestState.Downloading, 0.425, "Downloading 42%")]
    [InlineData(RequestState.Downloading, 0.999, "Downloading 99%")]   // never 100 until it is done
    [InlineData(RequestState.Downloaded, 1, "Downloaded")]
    public void Describe_status(RequestState state, double progress, string expected) =>
        Assert.Equal(expected, ArrRules.Describe(new DownloadStatus(state, progress)));

    [Fact]
    public void Time_left_text()
    {
        Assert.Null(ArrRules.TimeLeftText(null));
        Assert.Null(ArrRules.TimeLeftText(TimeSpan.Zero));
        Assert.Equal("Less than a minute left", ArrRules.TimeLeftText(TimeSpan.FromSeconds(20)));
        Assert.Equal("12 min left", ArrRules.TimeLeftText(TimeSpan.FromMinutes(12.5)));
        Assert.Equal("1 h 5 min left", ArrRules.TimeLeftText(TimeSpan.FromMinutes(65)));
    }

    [Fact]
    public void Episode_code() => Assert.Equal("S01E09", ArrRules.EpisodeCode(1, 9));

    [Theory]
    [InlineData(@"F:\TV\Breaking Bad", @"F:\TV")]
    [InlineData(@"F:\TV\Breaking Bad\", @"F:\TV")]
    [InlineData(@"f:\tv\Breaking Bad", @"F:\TV")]
    [InlineData(@"D:\Shows\Breaking Bad", @"D:/Shows/")]
    public void Root_folder_holding_a_show_folder(string showFolder, string expected)
    {
        var roots = new[] { new ArrRootFolder(@"E:\Other", null), new ArrRootFolder(@"F:\TV", null), new ArrRootFolder("D:/Shows/", null) };
        Assert.Equal(expected, ArrRules.RootFolderHolding(showFolder, roots)?.Path);
    }

    [Theory]
    [InlineData(@"F:\TV\Drama\Breaking Bad")]   // a root folder two levels up isn't enough
    [InlineData(@"G:\TV\Breaking Bad")]
    public void No_root_folder_holds_a_show_folder_elsewhere(string showFolder)
    {
        Assert.Null(ArrRules.RootFolderHolding(showFolder, [new ArrRootFolder(@"F:\TV", null)]));
        Assert.Equal(Path.GetDirectoryName(showFolder), ArrRules.ParentFolder(showFolder));
    }

    [Fact]
    public void Status_compares_seasons_downloading_by_value()
    {
        var a = new DownloadStatus(RequestState.Downloading, 0.5, null, [1, 2], new Dictionary<int, double> { [2] = 0.5 });
        var b = new DownloadStatus(RequestState.Downloading, 0.5, null, [1, 2], new Dictionary<int, double> { [2] = 0.5 });
        Assert.Equal(a, b);
        Assert.NotEqual(a, a with { SeasonsDownloading = new Dictionary<int, double> { [2] = 0.6 } });
        Assert.NotEqual(a, a with { SeasonsDownloading = null });
    }
}
