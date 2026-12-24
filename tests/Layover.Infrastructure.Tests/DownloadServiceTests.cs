using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Layover.Core.Settings;
using Layover.Infrastructure.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public class DownloadServiceTests
{
    private const string RadarrKey = "radarr-test-key";
    private const string SonarrKey = "sonarr-test-key";

    private readonly FakeArr _arr = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeFolders _folders = new();
    private readonly DownloadService _service;

    public DownloadServiceTests()
    {
        _settings.Current.RadarrApiKey = RadarrKey;
        _settings.Current.SonarrApiKey = SonarrKey;
        _service = new DownloadService(_settings, _folders, new FakeFactory(_arr), NullLogger<DownloadService>.Instance);

        // Options both apps share: profiles, root folders, naming
        _arr.On("GET", ":7878/api/v3/qualityprofile", """[{"id":1,"name":"Any"},{"id":4,"name":"HD-1080p"}]""");
        _arr.On("GET", ":7878/api/v3/rootfolder", """[{"path":"D:\\Elsewhere","freeSpace":5},{"path":"F:\\Movies","freeSpace":10}]""");
        _arr.On("GET", ":7878/api/v3/config/naming", """{"movieFolderFormat":"{Movie Title} ({Release Year})"}""");
        _arr.On("GET", ":8989/api/v3/qualityprofile", """[{"id":7,"name":"HD-1080p"}]""");
        _arr.On("GET", ":8989/api/v3/rootfolder", """[{"path":"F:\\TV"}]""");
        _arr.On("GET", ":8989/api/v3/config/naming", """{"seriesFolderFormat":"{Series TitleYear} {tmdb-{TmdbId}}"}""");
        _folders.Add(@"F:\Movies", LibraryKind.Movies);
        _folders.Add(@"F:\TV", LibraryKind.TvShows);
    }

    // ------------------------------------------------------------------ setup

    [Fact]
    public void Configured_follows_the_saved_keys()
    {
        Assert.True(_service.AnyConfigured);
        _settings.Current.RadarrApiKey = " ";
        Assert.False(_service.IsConfigured(ArrApp.Radarr));
        Assert.True(_service.AnyConfigured);
        _settings.Current.SonarrApiKey = null;
        Assert.False(_service.AnyConfigured);
    }

    [Fact]
    public async Task Test_connection_sends_the_key_as_a_header_only()
    {
        _arr.On("GET", ":7878/api/v3/system/status", """{"appName":"Radarr","version":"5.14.0.9383"}""");

        var result = await _service.TestConnectionAsync(ArrApp.Radarr, "localhost:7878/", "typed-key");

        Assert.True(result.Ok);
        Assert.Equal("Connected to Radarr 5.14.", result.Message);
        var request = Assert.Single(_arr.Requests);
        Assert.Equal("http://localhost:7878/api/v3/system/status", request.Url);
        Assert.Equal("typed-key", request.ApiKey);
        Assert.DoesNotContain("key", request.Url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Test_connection_without_a_typed_key_uses_the_saved_one()
    {
        _arr.On("GET", ":8989/api/v3/system/status", """{"appName":"Sonarr","version":"4.0.11"}""");
        Assert.True((await _service.TestConnectionAsync(ArrApp.Sonarr, ArrRules.DefaultSonarrUrl, null)).Ok);
        Assert.Equal(SonarrKey, _arr.Requests.Single().ApiKey);
    }

    [Fact]
    public async Task Test_connection_reports_a_rejected_key()
    {
        _arr.On("GET", ":7878/api/v3/system/status", "", HttpStatusCode.Unauthorized);
        var result = await _service.TestConnectionAsync(ArrApp.Radarr, ArrRules.DefaultRadarrUrl, "wrong");
        Assert.False(result.Ok);
        Assert.True(result.KeyRejected);
        Assert.Equal("Radarr didn't accept the API key.", result.Message);
    }

    [Fact]
    public async Task Test_connection_reports_nothing_running()
    {
        _arr.Unreachable = true;
        var result = await _service.TestConnectionAsync(ArrApp.Radarr, ArrRules.DefaultRadarrUrl, "key");
        Assert.False(result.Ok);
        Assert.False(result.KeyRejected);
        Assert.Equal("Radarr isn't running, or isn't at http://localhost:7878.", result.Message);
    }

    [Fact]
    public async Task Test_connection_notices_swapped_ports()
    {
        _arr.On("GET", ":7878/api/v3/system/status", """{"appName":"Sonarr","version":"4.0"}""");
        var result = await _service.TestConnectionAsync(ArrApp.Radarr, ArrRules.DefaultRadarrUrl, "key");
        Assert.False(result.Ok);
        Assert.Equal("That address is Sonarr, not Radarr.", result.Message);
    }

    [Fact]
    public async Task Test_connection_rejects_a_bad_address_without_a_request()
    {
        var result = await _service.TestConnectionAsync(ArrApp.Radarr, "ftp://x", "key");
        Assert.False(result.Ok);
        Assert.Empty(_arr.Requests);
    }

    [Fact]
    public async Task Options_read_profiles_roots_and_naming()
    {
        var options = await _service.GetOptionsAsync(ArrApp.Radarr);
        Assert.Equal(["Any", "HD-1080p"], options.Profiles.Select(p => p.Name));
        Assert.Equal([@"D:\Elsewhere", @"F:\Movies"], options.RootFolders.Select(r => r.Path));
        Assert.False(ArrRules.FolderFormatHasTmdbId(options.FolderFormat));
        Assert.True(ArrRules.FolderFormatHasTmdbId((await _service.GetOptionsAsync(ArrApp.Sonarr)).FolderFormat));
    }

    // ------------------------------------------------------------------ add a movie

    [Fact]
    public async Task Add_movie_posts_the_lookup_with_our_choices()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=27205",
                """{"title":"Inception","year":2010,"tmdbId":27205,"titleSlug":"inception-27205","images":[]}""");
        _arr.On("POST", ":7878/api/v3/movie", """{"id":12,"title":"Inception"}""", HttpStatusCode.Created);

        var outcome = await _service.AddMovieAsync(27205);

        Assert.Equal(AddResult.Added, outcome.Result);
        Assert.Equal("Requested Inception.", outcome.Message);
        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.Equal(27205, (int)body["tmdbId"]!);
        Assert.Equal("inception-27205", (string)body["titleSlug"]!);       // the lookup's fields go back as they came
        Assert.Equal(4, (int)body["qualityProfileId"]!);                   // 1080p, as nothing is saved
        Assert.Equal(@"F:\Movies", (string)body["rootFolderPath"]!);       // the root that is a Layover library
        Assert.True((bool)body["monitored"]!);
        Assert.Equal("released", (string)body["minimumAvailability"]!);
        Assert.True((bool)body["addOptions"]!["searchForMovie"]!);
        Assert.All(_arr.Requests, r => Assert.Equal(RadarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Add_movie_uses_the_saved_profile_and_root()
    {
        _settings.Current.RadarrQualityProfileId = 1;
        _settings.Current.RadarrRootFolder = @"D:\Elsewhere";
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=603", """{"title":"The Matrix","tmdbId":603}""");
        _arr.On("POST", ":7878/api/v3/movie", "{}", HttpStatusCode.Created);

        await _service.AddMovieAsync(603);

        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.Equal(1, (int)body["qualityProfileId"]!);
        Assert.Equal(@"D:\Elsewhere", (string)body["rootFolderPath"]!);
    }

    [Fact]
    public async Task Add_movie_maps_already_added_to_already_requested()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=603", """{"title":"The Matrix","tmdbId":603}""");
        _arr.On("POST", ":7878/api/v3/movie",
                """[{"propertyName":"TmdbId","errorMessage":"This movie has already been added","errorCode":"MovieExistsValidator"}]""",
                HttpStatusCode.BadRequest);

        var outcome = await _service.AddMovieAsync(603);

        Assert.Equal(AddResult.AlreadyRequested, outcome.Result);
        Assert.True(outcome.Ok);
    }

    [Fact]
    public async Task Add_movie_already_in_radarr_does_not_post()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=603", """{"id":5,"title":"The Matrix","tmdbId":603}""");
        var outcome = await _service.AddMovieAsync(603);
        Assert.Equal(AddResult.AlreadyRequested, outcome.Result);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "POST");
    }

    [Fact]
    public async Task Add_movie_passes_on_other_validation_errors()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=603", """{"title":"The Matrix","tmdbId":603}""");
        _arr.On("POST", ":7878/api/v3/movie", """[{"errorMessage":"Root folder path is not writable"}]""", HttpStatusCode.BadRequest);
        var outcome = await _service.AddMovieAsync(603);
        Assert.Equal(AddResult.Failed, outcome.Result);
        Assert.Equal("Root folder path is not writable", outcome.Message);
    }

    [Fact]
    public async Task Add_movie_not_found()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=1", "", HttpStatusCode.NotFound);
        Assert.Equal(AddResult.NotFound, (await _service.AddMovieAsync(1)).Result);
    }

    [Fact]
    public async Task Add_movie_without_radarr_set_up()
    {
        _settings.Current.RadarrApiKey = null;
        Assert.Equal(AddResult.NotConfigured, (await _service.AddMovieAsync(603)).Result);
        Assert.Empty(_arr.Requests);
    }

    [Fact]
    public async Task Add_movie_when_radarr_is_down_throws_a_readable_error()
    {
        _arr.Unreachable = true;
        var ex = await Assert.ThrowsAsync<ArrException>(() => _service.AddMovieAsync(603));
        Assert.Contains("Radarr isn't running", ex.Message);
        Assert.DoesNotContain(RadarrKey, ex.Message);
    }

    [Fact]
    public async Task A_server_error_message_is_passed_on()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=603", """{"message":"Search failed: TMDB is down"}""", HttpStatusCode.InternalServerError);
        var ex = await Assert.ThrowsAsync<ArrException>(() => _service.AddMovieAsync(603));
        Assert.Equal("Radarr said: Search failed: TMDB is down", ex.Message);
    }

    // ------------------------------------------------------------------ add a show

    private const string BreakingBadLookup = """
        [{"title":"Breaking Bad","tvdbId":81189,"seriesType":"standard",
          "seasons":[{"seasonNumber":0,"monitored":false},{"seasonNumber":1,"monitored":false},
                     {"seasonNumber":2,"monitored":false},{"seasonNumber":5,"monitored":false}]}]
        """;

    [Theory]
    [InlineData(SeasonChoice.All, new[] { 1, 2, 5 })]
    [InlineData(SeasonChoice.First, new[] { 1 })]
    [InlineData(SeasonChoice.Latest, new[] { 5 })]
    public async Task Add_series_monitors_the_chosen_seasons(SeasonChoice choice, int[] monitored)
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", BreakingBadLookup);
        _arr.On("GET", ":8989/api/v3/languageprofile", "", HttpStatusCode.NotFound);   // Sonarr v4
        _arr.On("POST", ":8989/api/v3/series", """{"id":3}""", HttpStatusCode.Created);

        var outcome = await _service.AddSeriesAsync(81189, choice);

        Assert.Equal(AddResult.Added, outcome.Result);
        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        var on = body["seasons"]!.AsArray().Where(s => (bool)s!["monitored"]!).Select(s => (int)s!["seasonNumber"]!);
        Assert.Equal(monitored, on);
        Assert.Equal(7, (int)body["qualityProfileId"]!);
        Assert.Equal(@"F:\TV", (string)body["rootFolderPath"]!);
        Assert.True((bool)body["seasonFolder"]!);
        Assert.True((bool)body["addOptions"]!["searchForMissingEpisodes"]!);
        Assert.Null(body["addOptions"]!["monitor"]);   // so Sonarr follows the season flags
        Assert.Null(body["languageProfileId"]);
        Assert.All(_arr.Requests, r => Assert.Equal(SonarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Add_series_with_picked_seasons()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", BreakingBadLookup);
        _arr.On("GET", ":8989/api/v3/languageprofile", "", HttpStatusCode.NotFound);
        _arr.On("POST", ":8989/api/v3/series", "{}", HttpStatusCode.Created);

        await _service.AddSeriesAsync(81189, SeasonChoice.Picked, [2, 0]);

        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        var on = body["seasons"]!.AsArray().Where(s => (bool)s!["monitored"]!).Select(s => (int)s!["seasonNumber"]!);
        Assert.Equal([0, 2], on);
    }

    [Fact]
    public async Task Add_series_with_nothing_picked_does_not_post()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", BreakingBadLookup);
        var outcome = await _service.AddSeriesAsync(81189, SeasonChoice.Picked, []);
        Assert.Equal(AddResult.Failed, outcome.Result);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "POST");
    }

    [Fact]
    public async Task Add_series_on_sonarr_v3_sets_a_language_profile()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", BreakingBadLookup);
        _arr.On("GET", ":8989/api/v3/languageprofile", """[{"id":2,"name":"English"}]""");
        _arr.On("POST", ":8989/api/v3/series", "{}", HttpStatusCode.Created);

        await _service.AddSeriesAsync(81189, SeasonChoice.All);

        Assert.Equal(2, (int)_arr.Requests.Single(r => r.Method == "POST").Json!["languageProfileId"]!);
    }

    [Fact]
    public async Task Add_series_maps_already_added()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", BreakingBadLookup);
        _arr.On("GET", ":8989/api/v3/languageprofile", "", HttpStatusCode.NotFound);
        _arr.On("POST", ":8989/api/v3/series",
                """[{"errorMessage":"This series has already been added","errorCode":"SeriesExistsValidator"}]""", HttpStatusCode.BadRequest);
        Assert.Equal(AddResult.AlreadyRequested, (await _service.AddSeriesAsync(81189, SeasonChoice.All)).Result);
    }

    [Fact]
    public async Task Add_series_not_found()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:1", "[]");
        Assert.Equal(AddResult.NotFound, (await _service.AddSeriesAsync(1, SeasonChoice.All)).Result);
    }

    // ------------------------------------------------------------------ status

    [Fact]
    public async Task Movie_status_not_in_radarr()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=603", "[]");
        Assert.Equal(RequestState.NotRequested, (await _service.GetMovieStatusAsync(603)).State);
    }

    [Fact]
    public async Task Movie_status_downloaded()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=603", """[{"id":5,"hasFile":true,"monitored":true}]""");
        Assert.Equal(RequestState.Downloaded, (await _service.GetMovieStatusAsync(603)).State);
    }

    [Fact]
    public async Task Movie_status_downloading_with_progress()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=603", """[{"id":5,"hasFile":false,"monitored":true}]""");
        _arr.On("GET", ":7878/api/v3/queue/details?movieId=5", """[{"size":1000,"sizeleft":580,"status":"downloading"}]""");

        var status = await _service.GetMovieStatusAsync(603);

        Assert.Equal(RequestState.Downloading, status.State);
        Assert.Equal(0.42, status.Progress, 3);
        Assert.Equal("Downloading 42%", ArrRules.Describe(status));
    }

    [Fact]
    public async Task Movie_status_requested_and_waiting()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=603", """[{"id":5,"hasFile":false,"monitored":true}]""");
        _arr.On("GET", ":7878/api/v3/queue/details?movieId=5", "[]");
        var status = await _service.GetMovieStatusAsync(603);
        Assert.Equal(RequestState.Requested, status.State);
        Assert.Equal("Waiting for a release", status.Detail);
    }

    [Fact]
    public async Task Status_without_the_app_set_up_is_not_requested()
    {
        _settings.Current.RadarrApiKey = null;
        Assert.Equal(DownloadStatus.None, await _service.GetMovieStatusAsync(603));
        Assert.Empty(_arr.Requests);
    }

    [Fact]
    public async Task Series_status_counts_episodes()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=81189", """[{"id":3,"statistics":{"episodeFileCount":4,"episodeCount":10}}]""");
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=3&includeEpisode=true", "[]");
        var status = await _service.GetSeriesStatusAsync(81189);
        Assert.Equal(RequestState.Requested, status.State);
        Assert.Equal("4 of 10 episodes", status.Detail);
    }

    [Fact]
    public async Task Series_status_downloading_and_done()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=81189", """[{"id":3,"statistics":{"episodeFileCount":4,"episodeCount":10}}]""");
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=3&includeEpisode=true", """[{"size":100,"sizeleft":0},{"size":100,"sizeleft":100}]""");
        var downloading = await _service.GetSeriesStatusAsync(81189);
        Assert.Equal(RequestState.Downloading, downloading.State);
        Assert.Equal(0.5, downloading.Progress, 3);
        Assert.Equal("2 episodes in the queue", downloading.Detail);

        _arr.On("GET", ":8989/api/v3/series?tvdbId=81189", """[{"id":3,"statistics":{"episodeFileCount":10,"episodeCount":10}}]""");
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=3&includeEpisode=true", "[]");
        Assert.Equal(RequestState.Downloaded, (await _service.GetSeriesStatusAsync(81189)).State);
    }

    [Fact]
    public async Task Series_status_lists_the_monitored_seasons_and_compares_by_value()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", """
            [{"id":5,"statistics":{"episodeFileCount":10,"episodeCount":10},
              "seasons":[{"seasonNumber":2,"monitored":false},{"seasonNumber":1,"monitored":true},{"seasonNumber":0,"monitored":false}]}]
            """);
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=5&includeEpisode=true", "[]");

        var first = await _service.GetSeriesStatusAsync(121361);
        var second = await _service.GetSeriesStatusAsync(121361);

        Assert.Equal(RequestState.Downloaded, first.State);
        Assert.Equal([1], first.MonitoredSeasons!);
        Assert.Equal(first, second);   // a fresh list with the same seasons is no change
        Assert.NotEqual(first, first with { MonitoredSeasons = [1, 2] });
    }

    // ------------------------------------------------------------------ more seasons

    private const string GameOfThrones = """
        [{"id":5,"title":"Game of Thrones","monitored":true,"qualityProfileId":4,
          "seasons":[{"seasonNumber":0,"monitored":false},{"seasonNumber":1,"monitored":true},
                     {"seasonNumber":2,"monitored":false},{"seasonNumber":3,"monitored":false}]}]
        """;

    [Fact]
    public async Task Add_seasons_monitors_them_keeps_the_rest_and_searches()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", GameOfThrones);
        _arr.On("PUT", ":8989/api/v3/series/5", "{}");
        _arr.On("POST", ":8989/api/v3/command", "{}");

        var outcome = await _service.AddSeasonsAsync(121361, [3, 2]);

        Assert.True(outcome.Ok);
        Assert.Equal("Requested 2 more seasons of Game of Thrones.", outcome.Message);
        var put = _arr.Requests.Single(r => r.Method == "PUT").Json!;
        var monitored = put["seasons"]!.AsArray().ToDictionary(s => (int)s!["seasonNumber"]!, s => (bool)s!["monitored"]!);
        Assert.Equal(new Dictionary<int, bool> { [0] = false, [1] = true, [2] = true, [3] = true }, monitored);
        Assert.Equal(4, (int)put["qualityProfileId"]!);   // the rest of the series goes back unchanged

        var searches = _arr.Requests.Where(r => r.Method == "POST").Select(r => r.Json!).ToList();
        Assert.Equal([2, 3], searches.Select(j => (int)j["seasonNumber"]!));
        Assert.All(searches, j => Assert.Equal(("SeasonSearch", 5), ((string)j["name"]!, (int)j["seriesId"]!)));
        Assert.All(_arr.Requests, r => Assert.Equal(SonarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Add_one_season_names_it()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", GameOfThrones);
        _arr.On("PUT", ":8989/api/v3/series/5", "{}");
        _arr.On("POST", ":8989/api/v3/command", "{}");
        Assert.Equal("Requested season 2 of Game of Thrones.", (await _service.AddSeasonsAsync(121361, [2])).Message);
    }

    [Fact]
    public async Task Add_seasons_to_a_show_sonarr_lost_changes_nothing()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", "[]");
        var outcome = await _service.AddSeasonsAsync(121361, [2]);
        Assert.Equal(AddResult.NotFound, outcome.Result);
        Assert.DoesNotContain(_arr.Requests, r => r.Method is "PUT" or "POST");
    }

    [Fact]
    public async Task Add_seasons_sonarr_does_not_list_changes_nothing()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", GameOfThrones);
        var outcome = await _service.AddSeasonsAsync(121361, [9]);
        Assert.Equal(AddResult.NotFound, outcome.Result);
        Assert.DoesNotContain(_arr.Requests, r => r.Method is "PUT" or "POST");
    }

    [Fact]
    public async Task Series_status_gives_progress_per_season()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", """
            [{"id":5,"statistics":{"episodeFileCount":10,"episodeCount":30},
              "seasons":[{"seasonNumber":1,"monitored":true},{"seasonNumber":3,"monitored":true},{"seasonNumber":4,"monitored":true}]}]
            """);
        // Newer Sonarr puts the season at the top level; older versions only inside the episode
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=5&includeEpisode=true", """
            [{"seasonNumber":3,"size":100,"sizeleft":20},{"seasonNumber":3,"size":100,"sizeleft":100},
             {"episode":{"seasonNumber":4},"size":100,"sizeleft":50},{"size":100,"sizeleft":0}]
            """);

        var status = await _service.GetSeriesStatusAsync(121361);

        Assert.Equal(RequestState.Downloading, status.State);
        Assert.Equal(new Dictionary<int, double> { [3] = 0.4, [4] = 0.5 }, status.SeasonsDownloading!.ToDictionary());
    }

    // ------------------------------------------------------------------ more seasons for a library show

    private const string GameOfThronesLookup = """
        [{"title":"Game of Thrones","tvdbId":121361,
          "seasons":[{"seasonNumber":0,"monitored":true},{"seasonNumber":1,"monitored":true},
                     {"seasonNumber":2,"monitored":true},{"seasonNumber":3,"monitored":true}]}]
        """;

    [Fact]
    public async Task Library_seasons_for_a_show_sonarr_has_switch_them_on()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", GameOfThrones);
        _arr.On("PUT", ":8989/api/v3/series/5", "{}");
        _arr.On("POST", ":8989/api/v3/command", "{}");

        var outcome = await _service.RequestLibrarySeasonsAsync(121361, @"F:\TV\Game of Thrones", [3]);

        Assert.Equal("Requested season 3 of Game of Thrones.", outcome.Message);
        Assert.Single(_arr.Requests, r => r.Method == "PUT");
        Assert.Equal(3, (int)_arr.Requests.Single(r => r.Method == "POST").Json!["seasonNumber"]!);
        Assert.DoesNotContain(_arr.Requests, r => r.Url.Contains("lookup", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Library_seasons_for_a_show_sonarr_lacks_add_it_at_its_own_folder()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", "[]");
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:121361", GameOfThronesLookup);
        _arr.On("GET", ":8989/api/v3/languageprofile", "", HttpStatusCode.NotFound);
        _arr.On("POST", ":8989/api/v3/series", """{"id":9}""", HttpStatusCode.Created);

        var outcome = await _service.RequestLibrarySeasonsAsync(121361, @"F:\TV\Game of Thrones\", [3, 2]);

        Assert.True(outcome.Ok);
        Assert.Equal("Requested 2 more seasons of Game of Thrones.", outcome.Message);
        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.Equal(@"F:\TV\Game of Thrones", (string)body["path"]!);
        Assert.Equal(@"F:\TV", (string)body["rootFolderPath"]!);
        var monitored = body["seasons"]!.AsArray().ToDictionary(s => (int)s!["seasonNumber"]!, s => (bool)s!["monitored"]!);
        Assert.Equal(new Dictionary<int, bool> { [0] = false, [1] = false, [2] = true, [3] = true }, monitored);   // season 1 is on disk
        Assert.Equal(7, (int)body["qualityProfileId"]!);
        Assert.True((bool)body["seasonFolder"]!);
        Assert.True((bool)body["addOptions"]!["searchForMissingEpisodes"]!);
        Assert.Null(body["addOptions"]!["monitor"]);
        Assert.All(_arr.Requests, r => Assert.Equal(SonarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Library_seasons_outside_sonarrs_root_folders_ask_for_one_first()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", "[]");
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:121361", GameOfThronesLookup);

        var outcome = await _service.RequestLibrarySeasonsAsync(121361, @"F:\Media\TV Shows\Game of Thrones", [2]);

        Assert.Equal(AddResult.Failed, outcome.Result);
        Assert.StartsWith(@"Add F:\Media\TV Shows as a root folder in Sonarr first", outcome.Message);
        Assert.DoesNotContain(_arr.Requests, r => r.Method is "PUT" or "POST");
    }

    [Fact]
    public async Task Library_seasons_sonarr_does_not_list_add_nothing()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", "[]");
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:121361", GameOfThronesLookup);
        var outcome = await _service.RequestLibrarySeasonsAsync(121361, @"F:\TV\Game of Thrones", [9]);
        Assert.Equal(AddResult.NotFound, outcome.Result);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "POST");
    }

    [Fact]
    public async Task Library_seasons_with_none_ticked_or_sonarr_not_set_up_send_nothing()
    {
        Assert.Equal(AddResult.Failed, (await _service.RequestLibrarySeasonsAsync(121361, @"F:\TV\Game of Thrones", [])).Result);
        _settings.Current.SonarrApiKey = null;
        Assert.Equal(AddResult.NotConfigured, (await _service.RequestLibrarySeasonsAsync(121361, @"F:\TV\Game of Thrones", [2])).Result);
        Assert.Empty(_arr.Requests);
    }

    // ------------------------------------------------------------------ cancel

    [Fact]
    public async Task Cancel_movie_stops_its_downloads_then_removes_it_keeping_files()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=129", """[{"id":8,"hasFile":false}]""");
        _arr.On("GET", ":7878/api/v3/queue/details?movieId=8", """[{"id":41,"size":10,"sizeleft":5},{"id":42,"size":10,"sizeleft":9}]""");
        _arr.On("DELETE", ":7878/api/v3/queue/41?removeFromClient=true&blocklist=false", "");
        _arr.On("DELETE", ":7878/api/v3/queue/42?removeFromClient=true&blocklist=false", "");
        _arr.On("DELETE", ":7878/api/v3/movie/8?deleteFiles=false&addImportExclusion=false", "");

        var outcome = await _service.CancelMovieAsync(129);

        Assert.Equal(new CancelOutcome(true, 2), outcome);
        var deletes = _arr.Requests.Where(r => r.Method == "DELETE").Select(r => r.Url[(r.Url.IndexOf("/api/v3/") + 8)..]).ToList();
        Assert.Equal(["queue/41?removeFromClient=true&blocklist=false", "queue/42?removeFromClient=true&blocklist=false",
                      "movie/8?deleteFiles=false&addImportExclusion=false"], deletes);   // downloads first, never files
        Assert.All(_arr.Requests, r => Assert.Equal(RadarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Cancel_movie_not_in_radarr_does_nothing()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=129", "[]");
        Assert.Equal(new CancelOutcome(false, 0), await _service.CancelMovieAsync(129));
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "DELETE");
    }

    [Fact]
    public async Task Cancel_series_removes_it_from_sonarr_keeping_episodes()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=81189", """[{"id":3}]""");
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=3", """[{"id":7}]""");
        _arr.On("DELETE", ":8989/api/v3/queue/7?removeFromClient=true&blocklist=false", "");
        _arr.On("DELETE", ":8989/api/v3/series/3?deleteFiles=false&addImportListExclusion=false", "");

        Assert.Equal(new CancelOutcome(true, 1), await _service.CancelSeriesAsync(81189));
        Assert.Contains(_arr.Requests, r => r.Method == "DELETE" && r.Url.EndsWith("series/3?deleteFiles=false&addImportListExclusion=false"));
    }

    // ------------------------------------------------------------------ forget (after Delete from library)

    [Fact]
    public async Task Forget_finds_a_show_by_its_folder_and_removes_it_without_files()
    {
        // Two entries share a TMDB id; the folder decides
        _arr.On("GET", ":8989/api/v3/series", """
            [{"id":3,"tmdbId":209867,"path":"D:\\TV\\Frieren (2023) [old]"},
             {"id":4,"tmdbId":209867,"path":"d:\\tv\\frieren (2023)\\"}]
            """);
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=4", """[{"id":7}]""");
        _arr.On("DELETE", ":8989/api/v3/queue/7?removeFromClient=true&blocklist=false", "");
        _arr.On("DELETE", ":8989/api/v3/series/4?deleteFiles=false&addImportListExclusion=false", "");

        Assert.True(await _service.ForgetAsync(ArrApp.Sonarr, 209867, @"D:\TV\Frieren (2023)"));

        var deletes = _arr.Requests.Where(r => r.Method == "DELETE").Select(r => r.Url[(r.Url.IndexOf("/api/v3/") + 8)..]).ToList();
        Assert.Equal(["queue/7?removeFromClient=true&blocklist=false", "series/4?deleteFiles=false&addImportListExclusion=false"], deletes);
        Assert.All(_arr.Requests, r => Assert.Equal(SonarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Forget_falls_back_to_the_tmdb_id_for_a_loose_movie()
    {
        _arr.On("GET", ":7878/api/v3/movie", """[{"id":5,"tmdbId":27205,"path":"D:\\Movies\\Inception (2010)"},{"id":6,"tmdbId":949,"path":"D:\\Movies\\Heat (1995)"}]""");
        _arr.On("GET", ":7878/api/v3/queue/details?movieId=6", "[]");
        _arr.On("DELETE", ":7878/api/v3/movie/6?deleteFiles=false&addImportExclusion=false", "");

        Assert.True(await _service.ForgetAsync(ArrApp.Radarr, 949, @"D:\Movies"));
        Assert.Single(_arr.Requests, r => r.Method == "DELETE");
    }

    [Fact]
    public async Task Forget_a_title_the_app_does_not_have_changes_nothing()
    {
        _arr.On("GET", ":7878/api/v3/movie", """[{"id":5,"tmdbId":27205,"path":"D:\\Movies\\Inception (2010)"}]""");

        Assert.False(await _service.ForgetAsync(ArrApp.Radarr, 949, @"D:\Movies\Heat (1995)"));
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "DELETE");
    }

    [Fact]
    public async Task Cancel_partly_downloaded_series_keeps_it_and_stops_only_unfinished_seasons()
    {
        // Season 1 finished, season 2 half done, season 3 not aired yet, specials never wanted
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", """
            [{"id":5,"title":"Game of Thrones","qualityProfileId":4,"statistics":{"episodeFileCount":15},
              "seasons":[{"seasonNumber":0,"monitored":false,"statistics":{"episodeFileCount":0,"episodeCount":0}},
                         {"seasonNumber":1,"monitored":true,"statistics":{"episodeFileCount":10,"episodeCount":10}},
                         {"seasonNumber":2,"monitored":true,"statistics":{"episodeFileCount":5,"episodeCount":10}},
                         {"seasonNumber":3,"monitored":true,"statistics":{"episodeFileCount":0,"episodeCount":0}}]}]
            """);
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=5", """[{"id":7},{"id":8}]""");
        _arr.On("DELETE", ":8989/api/v3/queue/7?removeFromClient=true&blocklist=false", "");
        _arr.On("DELETE", ":8989/api/v3/queue/8?removeFromClient=true&blocklist=false", "");
        _arr.On("PUT", ":8989/api/v3/series/5", "{}");

        var outcome = await _service.CancelSeriesAsync(121361);

        Assert.True(outcome.Cancelled);
        Assert.Equal(2, outcome.DownloadsStopped);
        Assert.Equal([2, 3], outcome.SeasonsStopped!);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "DELETE" && r.Url.Contains("/series/"));   // the show stays
        var put = _arr.Requests.Single(r => r.Method == "PUT").Json!;
        var monitored = put["seasons"]!.AsArray().ToDictionary(s => (int)s!["seasonNumber"]!, s => (bool)s!["monitored"]!);
        Assert.Equal(new Dictionary<int, bool> { [0] = false, [1] = true, [2] = false, [3] = false }, monitored);
        Assert.Equal(4, (int)put["qualityProfileId"]!);
    }

    [Fact]
    public async Task Cancel_series_with_only_finished_seasons_left_just_stops_downloads()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=121361", """
            [{"id":5,"statistics":{"episodeFileCount":10},
              "seasons":[{"seasonNumber":1,"monitored":true,"statistics":{"episodeFileCount":10,"episodeCount":10}}]}]
            """);
        _arr.On("GET", ":8989/api/v3/queue/details?seriesId=5", """[{"id":7}]""");
        _arr.On("DELETE", ":8989/api/v3/queue/7?removeFromClient=true&blocklist=false", "");

        var outcome = await _service.CancelSeriesAsync(121361);

        Assert.Equal((true, 1), (outcome.Cancelled, outcome.DownloadsStopped));
        Assert.Empty(outcome.SeasonsStopped!);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "PUT" || (r.Method == "DELETE" && r.Url.Contains("/series/")));
    }

    [Fact]
    public async Task Cancel_without_the_app_set_up_does_nothing()
    {
        _settings.Current.RadarrApiKey = null;
        Assert.False((await _service.CancelMovieAsync(129)).Cancelled);
        Assert.Empty(_arr.Requests);
    }

    [Fact]
    public async Task Cancel_when_radarr_refuses_throws_a_readable_error()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=129", """[{"id":8}]""");
        _arr.On("GET", ":7878/api/v3/queue/details?movieId=8", "[]");
        _arr.On("DELETE", ":7878/api/v3/movie/8?deleteFiles=false&addImportExclusion=false", """{"message":"Database is locked"}""", HttpStatusCode.InternalServerError);
        var ex = await Assert.ThrowsAsync<ArrException>(() => _service.CancelMovieAsync(129));
        Assert.Equal("Radarr said: Database is locked", ex.Message);
    }

    // ------------------------------------------------------------------ queue and imports

    [Fact]
    public async Task Queue_combines_both_apps()
    {
        _arr.On("GET", ":7878/api/v3/queue?page=1&pageSize=100&includeMovie=true", """
            {"records":[{"movie":{"title":"Inception","year":2010,"tmdbId":27205},"size":200,"sizeleft":50,
                         "status":"downloading","trackedDownloadStatus":"ok","trackedDownloadState":"downloading","timeleft":"00:12:30"}]}
            """);
        _arr.On("GET", ":8989/api/v3/queue?page=1&pageSize=100&includeSeries=true&includeEpisode=true", """
            {"records":[{"series":{"title":"Breaking Bad","tvdbId":81189,"tmdbId":1396},"episode":{"seasonNumber":1,"episodeNumber":2},
                         "size":100,"sizeleft":0,"status":"completed","trackedDownloadStatus":"warning",
                         "trackedDownloadState":"importPending",
                         "statusMessages":[{"title":"x","messages":["No files found are eligible for import"]}]}]}
            """);

        var queue = await _service.GetQueueAsync();

        Assert.Equal(2, queue.Count);
        var movie = queue[0];
        Assert.Equal((ArrApp.Radarr, 27205, "Inception (2010)", "Downloading"), (movie.App, movie.TmdbId!.Value, movie.Title, movie.Status));
        Assert.Equal(0.75, movie.Progress, 3);
        Assert.Equal(TimeSpan.FromSeconds(750), movie.TimeLeft);
        Assert.False(movie.HasProblem);

        var episode = queue[1];
        Assert.Equal((ArrApp.Sonarr, 81189, "S01E02", "Waiting to import"), (episode.App, episode.TvdbId!.Value, episode.Episode, episode.Status));
        Assert.Equal("No files found are eligible for import", episode.Problem);
    }

    [Fact]
    public async Task Queue_skips_an_app_that_is_not_set_up()
    {
        _settings.Current.SonarrApiKey = null;
        _arr.On("GET", ":7878/api/v3/queue?page=1&pageSize=100&includeMovie=true", """{"records":[]}""");
        Assert.Empty(await _service.GetQueueAsync());
        Assert.DoesNotContain(_arr.Requests, r => r.Url.Contains(":8989"));
    }

    [Fact]
    public async Task Requested_ids_list_every_movie_and_show_by_tmdb_id()
    {
        _arr.On("GET", ":7878/api/v3/movie", """[{"id":1,"tmdbId":603},{"id":2,"tmdbId":27205},{"id":3}]""");
        _arr.On("GET", ":8989/api/v3/series", """[{"id":5,"tvdbId":121361,"tmdbId":1399},{"id":6,"tvdbId":81189,"tmdbId":0}]""");

        var ids = await _service.GetRequestedIdsAsync();

        Assert.Equal([603, 27205], ids.Movies.Order());
        Assert.Equal([1399], ids.Shows);   // an older Sonarr without TMDB ids just leaves the show out
        Assert.All(_arr.Requests, r => Assert.Equal(r.Url.Contains(":7878") ? RadarrKey : SonarrKey, r.ApiKey));
    }

    [Fact]
    public async Task Requested_ids_skip_an_app_that_is_not_set_up()
    {
        _settings.Current.RadarrApiKey = null;
        _arr.On("GET", ":8989/api/v3/series", """[{"id":5,"tmdbId":1399}]""");

        var ids = await _service.GetRequestedIdsAsync();

        Assert.Empty(ids.Movies);
        Assert.Equal([1399], ids.Shows);
        Assert.DoesNotContain(_arr.Requests, r => r.Url.Contains(":7878"));
    }

    [Fact]
    public async Task Imports_since_keep_only_imports()
    {
        var since = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        _arr.On("GET", ":7878/api/v3/history/since?date=2026-12-23T10%3A00%3A00Z&includeMovie=true", """
            [{"id":1,"eventType":"grabbed","date":"2026-12-23T10:01:00Z","movie":{"title":"Inception"}},
             {"id":2,"eventType":"downloadFolderImported","date":"2026-12-23T10:30:00Z","movie":{"title":"Inception"}}]
            """);
        _arr.On("GET", ":8989/api/v3/history/since?date=2026-12-23T10%3A00%3A00Z&includeSeries=true&includeEpisode=true", """
            [{"id":9,"eventType":"downloadFolderImported","date":"2026-12-23T10:40:00Z",
              "series":{"title":"Breaking Bad"},"episode":{"seasonNumber":1,"episodeNumber":1}}]
            """);

        var imports = await _service.GetImportsSinceAsync(since);

        Assert.Equal(2, imports.Count);
        Assert.Equal((ArrApp.Sonarr, 9, "Breaking Bad", "S01E01"), (imports[0].App, imports[0].Id, imports[0].Title, imports[0].Episode));
        Assert.Equal((ArrApp.Radarr, 2, "Inception"), (imports[1].App, imports[1].Id, imports[1].Title));
    }

    [Fact]
    public async Task Imports_carry_the_file_download_and_original_language()
    {
        var since = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        _arr.On("GET", ":7878/api/v3/history/since?date=2026-12-23T10%3A00%3A00Z&includeMovie=true", "[]");
        _arr.On("GET", ":8989/api/v3/history/since?date=2026-12-23T10%3A00%3A00Z&includeSeries=true&includeEpisode=true", """
            [{"id":9,"eventType":"downloadFolderImported","date":"2026-12-23T10:40:00Z","downloadId":"ABC123",
              "data":{"importedPath":"F:\\TV\\Frieren\\Season 01\\Frieren S01E01.mkv"},
              "series":{"title":"Frieren","originalLanguage":{"id":8,"name":"Japanese"}},
              "episode":{"seasonNumber":1,"episodeNumber":1}}]
            """);

        var item = Assert.Single(await _service.GetImportsSinceAsync(since));

        Assert.Equal(@"F:\TV\Frieren\Season 01\Frieren S01E01.mkv", item.Path);
        Assert.Equal("ABC123", item.DownloadId);
        Assert.Equal("Japanese", item.OriginalLanguage);
    }

    // ------------------------------------------------------------------ language rules

    private const string RadarrProfiles = """
        [{"id":1,"name":"Any","language":{"id":1,"name":"English"},"formatItems":[{"format":50,"name":"Theirs","score":10}]},
         {"id":4,"name":"HD-1080p","language":{"id":1,"name":"English"},"formatItems":[]}]
        """;

    [Fact]
    public async Task Language_rules_add_formats_and_a_profile_per_language()
    {
        _arr.On("GET", ":7878/api/v3/customformat", """[{"id":50,"name":"Theirs"}]""");
        _arr.On("POST", ":7878/api/v3/customformat", """{"id":60}""", HttpStatusCode.Created);
        _arr.On("GET", ":7878/api/v3/qualityprofile", RadarrProfiles);
        _arr.On("POST", ":7878/api/v3/qualityprofile", """{"id":70}""", HttpStatusCode.Created);

        var message = await _service.SetUpLanguageRulesAsync(ArrApp.Radarr);

        var formats = _arr.Requests.Where(r => r.Method == "POST" && r.Url.EndsWith("customformat")).Select(r => r.Json!).ToList();
        Assert.Equal(LanguageRules.Formats("en").Count, formats.Count);
        Assert.All(formats, f => Assert.StartsWith(LanguageRules.Prefix, (string)f["name"]!));
        var spec = formats[0]["specifications"]![0]!;
        Assert.Equal("ReleaseTitleSpecification", (string)spec["implementation"]!);
        Assert.Equal("value", (string)spec["fields"]![0]!["name"]!);

        var profiles = _arr.Requests.Where(r => r.Method == "POST" && r.Url.EndsWith("qualityprofile")).Select(r => r.Json!).ToList();
        Assert.Equal(["Layover Japanese", "Layover Korean", "Layover Chinese"], profiles.Select(p => (string)p["name"]!));
        var korean = profiles[1];
        Assert.Null(korean["id"]);                                                     // a new profile
        Assert.Equal(-1, (int)korean["language"]!["id"]!);                             // Any: the formats decide
        Assert.Equal(0, (int)korean["minFormatScore"]!);
        Assert.Contains(korean["formatItems"]!.AsArray(), i => (string)i!["name"]! == "Theirs" && (int)i["score"]! == 0);  // copied from HD-1080p
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "PUT");                  // nothing of theirs is changed
        Assert.Contains("copied from HD-1080p", message);
    }

    [Fact]
    public async Task Language_rules_update_their_own_formats_and_profiles_in_place()
    {
        _settings.Current.RadarrQualityProfileId = 1;
        var formats = string.Join(',', LanguageRules.Formats("en").Select((f, i) => $$"""{"id":{{100 + i}},"name":"{{f.Name}}"}"""));
        _arr.On("GET", ":7878/api/v3/customformat", $$"""[{"id":50,"name":"Theirs"},{{formats}}]""");
        _arr.On("GET", ":7878/api/v3/qualityprofile", """
            [{"id":1,"name":"Any","formatItems":[{"format":50,"name":"Theirs","score":10}]},
             {"id":8,"name":"Layover Japanese","formatItems":[{"format":50,"name":"Theirs","score":-5}]},
             {"id":9,"name":"Layover Korean","formatItems":[]},
             {"id":10,"name":"Layover Chinese","formatItems":[]}]
            """);
        foreach (var id in Enumerable.Range(100, LanguageRules.Formats("en").Count)) _arr.On("PUT", $":7878/api/v3/customformat/{id}", "{}");
        foreach (var id in new[] { 8, 9, 10 }) _arr.On("PUT", $":7878/api/v3/qualityprofile/{id}", "{}");

        await _service.SetUpLanguageRulesAsync(ArrApp.Radarr);

        Assert.DoesNotContain(_arr.Requests, r => r.Method == "POST");
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "PUT" && r.Url.EndsWith("customformat/50"));
        Assert.Equal(LanguageRules.Formats("en").Count, _arr.Requests.Count(r => r.Method == "PUT" && r.Url.Contains("customformat/")));
        var japanese = _arr.Requests.Single(r => r.Method == "PUT" && r.Url.EndsWith("qualityprofile/8")).Json!;
        Assert.Equal(8, (int)japanese["id"]!);
        Assert.Contains(japanese["formatItems"]!.AsArray(), i => (string)i!["name"]! == "Theirs" && (int)i["score"]! == -5);  // their own edit kept
        Assert.Contains(japanese["formatItems"]!.AsArray(),
            i => (string)i!["name"]! == LanguageRules.OtherSubtitlesFormat && (int)i["score"]! == LanguageRules.Refuse);
    }

    [Fact]
    public async Task Language_rules_need_custom_formats()
    {
        _arr.On("GET", ":8989/api/v3/customformat", "", HttpStatusCode.NotFound);
        var ex = await Assert.ThrowsAsync<ArrException>(() => _service.SetUpLanguageRulesAsync(ArrApp.Sonarr));
        Assert.Contains("Sonarr v4", ex.Message);
    }

    // ------------------------------------------------------------------ request options

    [Fact]
    public async Task Add_movie_uses_the_profile_picked_for_the_request()
    {
        _arr.On("GET", ":7878/api/v3/movie/lookup/tmdb?tmdbId=496243", """{"title":"Parasite","tmdbId":496243}""");
        _arr.On("POST", ":7878/api/v3/movie", "{}", HttpStatusCode.Created);

        await _service.AddMovieAsync(496243, new RequestOptions(ProfileId: 9));

        Assert.Equal(9, (int)_arr.Requests.Single(r => r.Method == "POST").Json!["qualityProfileId"]!);
    }

    [Fact]
    public async Task Add_series_as_anime_sets_the_series_type()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:424536", """[{"title":"Frieren","tvdbId":424536,"seasons":[{"seasonNumber":1}]}]""");
        _arr.On("POST", ":8989/api/v3/series", """{"id":3}""", HttpStatusCode.Created);

        await _service.AddSeriesAsync(424536, SeasonChoice.All, null, new RequestOptions(ProfileId: 11, Anime: true));

        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.Equal("anime", (string)body["seriesType"]!);
        Assert.Equal(11, (int)body["qualityProfileId"]!);
    }

    [Fact]
    public async Task Add_series_without_options_keeps_the_standard_type()
    {
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:81189", """[{"title":"Breaking Bad","tvdbId":81189,"seasons":[{"seasonNumber":1}]}]""");
        _arr.On("POST", ":8989/api/v3/series", """{"id":3}""", HttpStatusCode.Created);

        await _service.AddSeriesAsync(81189, SeasonChoice.All);

        Assert.Null(_arr.Requests.Single(r => r.Method == "POST").Json!["seriesType"]);
    }

    // ------------------------------------------------------------------ picking a release

    private const string Releases = """
        [{"guid":"b","indexerId":2,"title":"Frieren.S01.VOSTFR","indexer":"Nyaa","size":2000,"seeders":90,
          "customFormatScore":-10000,"rejections":["Custom Formats score -10000 is below minimum"],"quality":{"quality":{"name":"WEBDL-1080p"}}},
         {"guid":"a","indexerId":1,"title":"[Group] Frieren S01 [1080p][ENG SUB]","indexer":"Nyaa","size":4294967296,"seeders":40,
          "customFormatScore":100,"rejections":[],"languages":[{"id":8,"name":"Japanese"}],"publishDate":"2026-12-01T00:00:00Z"},
         {"guid":"","title":"Broken"}]
        """;

    [Fact]
    public async Task Find_releases_for_a_movie_already_in_radarr()
    {
        _arr.On("GET", ":7878/api/v3/movie?tmdbId=27205", """[{"id":12,"title":"Inception"}]""");
        _arr.On("GET", ":7878/api/v3/release?movieId=12", Releases);

        var found = await _service.FindReleasesAsync(ArrApp.Radarr, 27205, null);

        Assert.Equal(["a", "b"], found.Select(r => r.Guid));                 // usable first, the one without a guid dropped
        var best = found[0];
        Assert.Equal((1, 4294967296L, 40, 100), (best.IndexerId, best.Size, best.Seeders, best.CustomFormatScore));
        Assert.Equal(["Japanese"], best.Languages);
        Assert.Contains("English subtitles", best.Hints);
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), best.PublishedUtc);
        Assert.True(found[1].IsRejected);
        Assert.Equal("WEBDL-1080p", found[1].Quality);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "POST");
    }

    [Fact]
    public async Task Find_releases_for_a_new_show_adds_it_quietly_first()
    {
        _arr.On("GET", ":8989/api/v3/series?tvdbId=424536", "[]");
        _arr.On("GET", ":8989/api/v3/series/lookup?term=tvdb:424536",
                """[{"title":"Frieren","tvdbId":424536,"seasons":[{"seasonNumber":1,"monitored":true},{"seasonNumber":2,"monitored":true}]}]""");
        _arr.On("POST", ":8989/api/v3/series", """{"id":3}""", HttpStatusCode.Created);
        _arr.On("GET", ":8989/api/v3/release?seriesId=3&seasonNumber=2", Releases);

        var found = await _service.FindReleasesAsync(ArrApp.Sonarr, 424536, 2, new RequestOptions(Anime: true));

        Assert.Equal(2, found.Count);
        var body = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.False((bool)body["monitored"]!);
        Assert.All(body["seasons"]!.AsArray(), s => Assert.False((bool)s!["monitored"]!));
        Assert.False((bool)body["addOptions"]!["searchForMissingEpisodes"]!);
        Assert.Equal("anime", (string)body["seriesType"]!);
    }

    [Fact]
    public async Task Grab_release_downloads_it_and_monitors_the_season()
    {
        _arr.On("POST", ":8989/api/v3/release", "{}");
        _arr.On("PUT", ":8989/api/v3/series/3", "{}");
        _arr.On("GET", ":8989/api/v3/series?tvdbId=424536",
                """[{"id":3,"monitored":false,"seasons":[{"seasonNumber":1,"monitored":false},{"seasonNumber":2,"monitored":false}]}]""");
        var release = new ReleaseInfo("a", 1, "Frieren S02", "Nyaa", 10, 5, null, 0, [], [], null);

        var outcome = await _service.GrabReleaseAsync(ArrApp.Sonarr, 424536, 2, release);

        Assert.True(outcome.Ok);
        var grab = _arr.Requests.Single(r => r.Method == "POST").Json!;
        Assert.Equal(("a", 1), ((string)grab["guid"]!, (int)grab["indexerId"]!));
        var put = _arr.Requests.Single(r => r.Method == "PUT").Json!;
        Assert.True((bool)put["monitored"]!);
        Assert.Equal([false, true], put["seasons"]!.AsArray().Select(s => (bool)s!["monitored"]!));
    }

    [Fact]
    public async Task Grab_release_reports_a_refusal()
    {
        _arr.On("POST", ":7878/api/v3/release", """{"message":"Release no longer in cache"}""", HttpStatusCode.BadRequest);
        var release = new ReleaseInfo("a", 1, "Inception", "x", 10, 5, null, 0, [], [], null);

        var outcome = await _service.GrabReleaseAsync(ArrApp.Radarr, 27205, null, release);

        Assert.False(outcome.Ok);
        Assert.DoesNotContain(_arr.Requests, r => r.Method == "PUT");
    }

    // ------------------------------------------------------------------ replacing a download

    [Fact]
    public async Task Replace_movie_download_blocklists_deletes_the_file_and_searches()
    {
        _arr.On("GET", ":7878/api/v3/history?page=1&pageSize=100&downloadId=ABC", """
            {"records":[{"id":31,"eventType":"grabbed","movieId":12},
                        {"id":32,"eventType":"downloadFolderImported","movieId":12,"data":{"importedPath":"F:\\Movies\\Parasite\\Parasite.mkv"}}]}
            """);
        _arr.On("POST", ":7878/api/v3/history/failed/31", "{}");
        _arr.On("GET", ":7878/api/v3/moviefile?movieId=12",
                """[{"id":5,"path":"F:\\Movies\\Parasite\\Parasite.mkv"},{"id":6,"path":"F:\\Movies\\Parasite\\Other.mkv"}]""");
        _arr.On("DELETE", ":7878/api/v3/moviefile/5", "");
        _arr.On("POST", ":7878/api/v3/command", "{}");

        var outcome = await _service.ReplaceDownloadAsync(ArrApp.Radarr, "ABC");

        Assert.True(outcome.Ok);
        Assert.Contains(_arr.Requests, r => r.Method == "POST" && r.Url.EndsWith("history/failed/31"));
        Assert.Equal(["moviefile/5"], _arr.Requests.Where(r => r.Method == "DELETE").Select(r => r.Url[(r.Url.LastIndexOf("/api/v3/") + 8)..]));
        var search = _arr.Requests.Single(r => r.Url.EndsWith("command")).Json!;
        Assert.Equal("MoviesSearch", (string)search["name"]!);
        Assert.Equal([12], search["movieIds"]!.AsArray().Select(i => (int)i!));
    }

    [Fact]
    public async Task Replace_episode_download_deletes_each_imported_episode_file_once()
    {
        _arr.On("GET", ":8989/api/v3/history?page=1&pageSize=100&downloadId=XYZ", """
            {"records":[{"id":41,"eventType":"grabbed","episodeId":100},{"id":42,"eventType":"grabbed","episodeId":101},
                        {"id":43,"eventType":"downloadFolderImported","episodeId":100},
                        {"id":44,"eventType":"downloadFolderImported","episodeId":101}]}
            """);
        _arr.On("GET", ":8989/api/v3/episode/100", """{"id":100,"episodeFileId":7}""");
        _arr.On("GET", ":8989/api/v3/episode/101", """{"id":101,"episodeFileId":7}""");   // a double episode file
        _arr.On("POST", ":8989/api/v3/history/failed/41", "{}");
        _arr.On("POST", ":8989/api/v3/history/failed/42", "{}");
        _arr.On("DELETE", ":8989/api/v3/episodefile/7", "");
        _arr.On("POST", ":8989/api/v3/command", "{}");

        await _service.ReplaceDownloadAsync(ArrApp.Sonarr, "XYZ");

        Assert.Equal(2, _arr.Requests.Count(r => r.Url.Contains("history/failed/")));
        Assert.Single(_arr.Requests, r => r.Method == "DELETE" && r.Url.EndsWith("episodefile/7"));
        var search = _arr.Requests.Single(r => r.Url.EndsWith("command")).Json!;
        Assert.Equal("EpisodeSearch", (string)search["name"]!);
        Assert.Equal([100, 101], search["episodeIds"]!.AsArray().Select(i => (int)i!));
    }

    [Fact]
    public async Task Replace_without_history_changes_nothing()
    {
        _arr.On("GET", ":7878/api/v3/history?page=1&pageSize=100&downloadId=OLD", """{"records":[]}""");

        var outcome = await _service.ReplaceDownloadAsync(ArrApp.Radarr, "OLD");

        Assert.Equal(AddResult.NotFound, outcome.Result);
        Assert.All(_arr.Requests, r => Assert.Equal("GET", r.Method));
    }

    // ------------------------------------------------------------------ fakes

    private sealed record Sent(string Method, string Url, string? ApiKey, JsonNode? Json);

    /// <summary>A pretend Radarr and Sonarr: answers by method and URL ending, and records what was sent.</summary>
    private sealed class FakeArr : HttpMessageHandler
    {
        private readonly Dictionary<(string, string), (string Body, HttpStatusCode Status)> _routes = [];
        public List<Sent> Requests { get; } = [];
        public bool Unreachable { get; set; }

        public void On(string method, string urlEnd, string body, HttpStatusCode status = HttpStatusCode.OK) =>
            _routes[(method, urlEnd)] = (body, status);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            var key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;
            var json = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct));
            Requests.Add(new Sent(request.Method.Method, url, key, json));

            if (Unreachable) throw new HttpRequestException("No connection could be made");
            var route = _routes.FirstOrDefault(r => r.Key.Item1 == request.Method.Method && url.EndsWith(r.Key.Item2, StringComparison.Ordinal));
            var (body, status) = route.Key.Item1 is null ? ("", HttpStatusCode.NotFound) : route.Value;
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FakeSettings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public string? TmdbApiKey => null;
        public Task SaveAsync() => Task.CompletedTask;
    }

    private sealed class FakeFolders : ILibraryFolderService
    {
        private readonly List<LibraryFolderInfo> _folders = [];
        public void Add(string path, LibraryKind kind) => _folders.Add(new(_folders.Count + 1, path, kind, true, null, 0, 0));
        public Task<IReadOnlyList<LibraryFolderInfo>> GetAllAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LibraryFolderInfo>>(_folders);
        public Task<LibraryFolder> AddAsync(string path, LibraryKind kind, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RemoveAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AvailabilityChange> RefreshAvailabilityAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}
