using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Downloads;

/// <summary><see cref="IDownloadService"/> over the Radarr and Sonarr v3 APIs.</summary>
public sealed class DownloadService(ISettingsService settings, ILibraryFolderService folders, IHttpClientFactory http,
                                    ILogger<DownloadService> log) : IDownloadService
{
    public const string HttpClientName = "arr";
    public const string SearchHttpClientName = "arr-search";

    public bool IsConfigured(ArrApp app) => !string.IsNullOrWhiteSpace(Key(app));

    public bool AnyConfigured => IsConfigured(ArrApp.Radarr) || IsConfigured(ArrApp.Sonarr);

    // ------------------------------------------------------------------ setup

    public async Task<ArrConnection> TestConnectionAsync(ArrApp app, string url, string? apiKey, CancellationToken ct = default)
    {
        var name = ArrRules.Name(app);
        var baseUrl = ArrRules.NormalizeUrl(url);
        if (baseUrl is null) return new(false, "That doesn't look like a web address. Try " + ArrRules.DefaultUrl(app) + ".");

        var key = string.IsNullOrWhiteSpace(apiKey) ? Key(app) : apiKey.Trim();
        if (string.IsNullOrWhiteSpace(key)) return new(false, $"Paste the API key from {name}, under Settings, General.");

        try
        {
            var status = await new ArrClient(http.CreateClient(HttpClientName), app, baseUrl, key).GetAsync("system/status", ct);
            var appName = Text(status, "appName");
            var version = Text(status, "version");
            if (appName is not null && !appName.Equals(name, StringComparison.OrdinalIgnoreCase))
                return new(false, $"That address is {appName}, not {name}.");
            return new(true, version is null ? $"Connected to {name}." : $"Connected to {name} {ShortVersion(version)}.", version);
        }
        catch (ArrException ex)
        {
            log.LogInformation("{App} connection test failed: {Reason}", name, ex.Message);
            return new(false, ex.Message, KeyRejected: ex.Message.Contains("API key", StringComparison.Ordinal));
        }
    }

    public async Task<ArrOptions> GetOptionsAsync(ArrApp app, CancellationToken ct = default)
    {
        var client = Client(app);
        var profiles = (await client.GetAsync("qualityprofile", ct) as JsonArray ?? [])
            .Select(p => new ArrProfile(Int(p, "id") ?? 0, Text(p, "name") ?? "Profile"))
            .Where(p => p.Id > 0)
            .ToList();
        var roots = (await client.GetAsync("rootfolder", ct) as JsonArray ?? [])
            .Select(r => new ArrRootFolder(Text(r, "path") ?? "", Long(r, "freeSpace")))
            .Where(r => r.Path.Length > 0)
            .ToList();
        var naming = await client.GetOptionalAsync("config/naming", ct);
        var format = Text(naming, app == ArrApp.Radarr ? "movieFolderFormat" : "seriesFolderFormat");
        return new ArrOptions(profiles, roots, format);
    }

    // ------------------------------------------------------------------ status

    public async Task<DownloadStatus> GetMovieStatusAsync(int tmdbId, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Radarr)) return DownloadStatus.None;
        var client = Client(ArrApp.Radarr);

        var movie = (await client.GetAsync($"movie?tmdbId={tmdbId}", ct) as JsonArray)?.FirstOrDefault();
        if (movie is null) return DownloadStatus.None;
        if (Bool(movie, "hasFile")) return new(RequestState.Downloaded);

        var queue = await client.GetAsync($"queue/details?movieId={Int(movie, "id")}", ct) as JsonArray ?? [];
        if (queue.Count > 0) return new(RequestState.Downloading, queue.Average(Progress), QueueDetail(queue[0]));

        return new(RequestState.Requested, 0, Bool(movie, "monitored") ? "Waiting for a release" : "Not monitored in Radarr");
    }

    public async Task<DownloadStatus> GetSeriesStatusAsync(int tvdbId, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Sonarr)) return DownloadStatus.None;
        var client = Client(ArrApp.Sonarr);

        var series = (await client.GetAsync($"series?tvdbId={tvdbId}", ct) as JsonArray)?.FirstOrDefault();
        if (series is null) return DownloadStatus.None;

        var stats = series["statistics"];
        var files = Int(stats, "episodeFileCount") ?? 0;
        var wanted = Int(stats, "episodeCount") ?? 0;   // monitored episodes that have aired
        var progressText = wanted > 0 ? $"{files} of {wanted} episodes" : null;
        var monitored = MonitoredSeasons(series);

        var queue = await client.GetAsync($"queue/details?seriesId={Int(series, "id")}&includeEpisode=true", ct) as JsonArray ?? [];
        if (queue.Count > 0)
            return new(RequestState.Downloading, queue.Average(Progress),
                       queue.Count == 1 ? "1 episode in the queue" : $"{queue.Count} episodes in the queue", monitored,
                       SeasonProgress(queue));

        if (wanted > 0 && files >= wanted) return new(RequestState.Downloaded, 1, progressText, monitored);
        return new(RequestState.Requested, 0, progressText ?? "Waiting for a release", monitored);
    }

    /// <summary>
    /// Average progress per season. A record carries its season number at the top level on newer Sonarr, and
    /// inside its episode on versions that leave that out.
    /// </summary>
    private static Dictionary<int, double> SeasonProgress(JsonArray queue) =>
        queue.Select(r => (Season: Int(r, "seasonNumber") ?? Int(r?["episode"], "seasonNumber"), Progress: Progress(r)))
             .Where(x => x.Season is not null)
             .GroupBy(x => x.Season!.Value)
             .ToDictionary(g => g.Key, g => g.Average(x => x.Progress));

    private static List<int> MonitoredSeasons(JsonNode series) =>
        (series["seasons"] as JsonArray ?? [])
            .Where(s => Bool(s, "monitored"))
            .Select(s => Int(s, "seasonNumber")).OfType<int>()
            .Order().ToList();

    // ------------------------------------------------------------------ add

    public async Task<AddOutcome> AddMovieAsync(int tmdbId, RequestOptions? options = null, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Radarr)) return new(AddResult.NotConfigured, "Set up Radarr in Settings first.");
        var client = Client(ArrApp.Radarr);

        // Radarr fills in everything it needs from its own lookup; we post that back with our choices
        if (await client.GetOptionalAsync($"movie/lookup/tmdb?tmdbId={tmdbId}", ct) is not JsonObject movie)
            return new(AddResult.NotFound, "Radarr couldn't find this movie.");
        var title = Text(movie, "title") ?? "This movie";
        if (Int(movie, "id") is > 0) return new(AddResult.AlreadyRequested, $"{title} is already in Radarr.");

        await PrepareNewMovieAsync(movie, options, search: true, ct);
        var outcome = await PostAddAsync(client, "movie", movie, title, ct);
        log.LogInformation("Asked Radarr for TMDB movie {TmdbId}: {Result}", tmdbId, outcome.Result);
        return outcome;
    }

    /// <summary>Our choices on top of Radarr's lookup. Without a search the movie is left unmonitored too.</summary>
    private async Task PrepareNewMovieAsync(JsonObject movie, RequestOptions? options, bool search, CancellationToken ct)
    {
        var (profile, root) = await ChoicesAsync(ArrApp.Radarr, ct);
        movie["qualityProfileId"] = options?.ProfileId ?? profile;
        movie["rootFolderPath"] = root;
        movie["monitored"] = search;
        movie["minimumAvailability"] = "released";
        movie["addOptions"] = new JsonObject { ["searchForMovie"] = search };
    }

    public async Task<AddOutcome> AddSeriesAsync(int tvdbId, SeasonChoice seasons, IReadOnlyList<int>? picked = null,
                                                 RequestOptions? options = null, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Sonarr)) return new(AddResult.NotConfigured, "Set up Sonarr in Settings first.");
        var client = Client(ArrApp.Sonarr);

        if ((await client.GetAsync($"series/lookup?term=tvdb:{tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not JsonObject series)
            return new(AddResult.NotFound, "Sonarr couldn't find this show.");
        var title = Text(series, "title") ?? "This show";
        if (Int(series, "id") is > 0) return new(AddResult.AlreadyRequested, $"{title} is already in Sonarr.");

        var seasonList = series["seasons"] as JsonArray ?? [];
        var numbers = seasonList.Select(s => Int(s, "seasonNumber")).OfType<int>().ToList();
        var monitor = ArrRules.SeasonsToMonitor(numbers, seasons, picked);
        if (monitor.Count == 0) return new(AddResult.Failed, "Choose at least one season.");
        foreach (var season in seasonList.OfType<JsonObject>())
            season["monitored"] = Int(season, "seasonNumber") is { } n && monitor.Contains(n);

        var (profile, root) = await ChoicesAsync(ArrApp.Sonarr, ct);
        series["rootFolderPath"] = root;
        await PrepareNewSeriesAsync(client, series, options?.ProfileId ?? profile, ct, options?.Anime == true);

        var outcome = await PostAddAsync(client, "series", series, title, ct);
        log.LogInformation("Asked Sonarr for TVDB show {TvdbId} ({Seasons}{Anime}): {Result}", tvdbId, seasons,
                           options?.Anime == true ? ", anime" : "", outcome.Result);
        return outcome;
    }

    /// <summary>What every new series gets: profile, season folders, a language profile on v3, and a search.</summary>
    /// <param name="search">False adds the show quietly (unmonitored, no search), for picking a release by hand.</param>
    private static async Task PrepareNewSeriesAsync(ArrClient client, JsonObject series, int profile, CancellationToken ct,
                                                    bool anime = false, bool search = true)
    {
        series["qualityProfileId"] = profile;
        series["monitored"] = search;
        series["seasonFolder"] = true;
        if (anime) series["seriesType"] = "anime";

        // Sonarr v3 also needs a language profile; v4 dropped them (the endpoint may be gone or a stub)
        if ((await client.GetOptionalAsync("languageprofile", ct) as JsonArray)?.FirstOrDefault() is { } language
            && Int(language, "id") is { } languageId)
            series["languageProfileId"] = languageId;

        // No "monitor" option: Sonarr then follows the season flags, and searches only those seasons
        series["addOptions"] = new JsonObject
        {
            ["searchForMissingEpisodes"] = search,
            ["searchForCutoffUnmetEpisodes"] = false,
            ["ignoreEpisodesWithFiles"] = false,
            ["ignoreEpisodesWithoutFiles"] = false,
        };
    }

    public async Task<AddOutcome> RequestLibrarySeasonsAsync(int tvdbId, string showFolder, IReadOnlyList<int> seasons,
                                                             CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Sonarr)) return new(AddResult.NotConfigured, "Set up Sonarr in Settings first.");
        if (seasons.Count == 0) return new(AddResult.Failed, "Choose at least one season.");
        var client = Client(ArrApp.Sonarr);

        // Sonarr already looks after this show: just switch the seasons on
        if ((await client.GetAsync($"series?tvdbId={tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not null)
            return await AddSeasonsAsync(tvdbId, seasons, ct);

        if ((await client.GetAsync($"series/lookup?term=tvdb:{tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not JsonObject series)
            return new(AddResult.NotFound, "Sonarr couldn't find this show.");
        var title = Text(series, "title") ?? "This show";

        // Point Sonarr at the folder the show is already in, so it adopts those episodes instead of making a
        // second folder. That only works when the folder sits directly in one of Sonarr's root folders.
        var options = await GetOptionsAsync(ArrApp.Sonarr, ct);
        if (ArrRules.RootFolderHolding(showFolder, options.RootFolders) is not { } root)
            return new(AddResult.Failed,
                $"Add {ArrRules.ParentFolder(showFolder) ?? "the folder this show is in"} as a root folder in Sonarr first (Settings, Media Management), " +
                "so it can use the episodes you already have.");

        var wanted = seasons.ToHashSet();
        var found = new List<int>();
        foreach (var season in (series["seasons"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var number = Int(season, "seasonNumber");
            var on = number is { } n && wanted.Contains(n);
            season["monitored"] = on;
            if (on) found.Add(number!.Value);
        }
        if (found.Count == 0) return new(AddResult.NotFound, $"Sonarr doesn't list those seasons of {title} yet.");

        var profile = ArrRules.PickProfile(options.Profiles, settings.Current.SonarrQualityProfileId)
                      ?? throw new ArrException("Sonarr has no quality profiles.");
        series["path"] = showFolder.TrimEnd('\\', '/');
        series["rootFolderPath"] = root.Path;
        await PrepareNewSeriesAsync(client, series, profile.Id, ct);

        var outcome = await PostAddAsync(client, "series", series, title, ct);
        log.LogInformation("Added library show TVDB {TvdbId} to Sonarr at its own folder, seasons {Seasons}: {Result}",
                           tvdbId, string.Join(", ", found.Order()), outcome.Result);
        return outcome.Result == AddResult.Added ? new(AddResult.Added, $"Requested {SeasonsText(found)} of {title}.") : outcome;
    }

    private static string SeasonsText(IReadOnlyList<int> seasons) => seasons switch
    {
        [0] => "the specials",
        [var only] => $"season {only}",
        _ => $"{seasons.Count} more seasons",
    };

    public async Task<AddOutcome> AddSeasonsAsync(int tvdbId, IReadOnlyList<int> seasons, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Sonarr)) return new(AddResult.NotConfigured, "Set up Sonarr in Settings first.");
        if (seasons.Count == 0) return new(AddResult.Failed, "Choose at least one season.");
        var client = Client(ArrApp.Sonarr);

        if ((await client.GetAsync($"series?tvdbId={tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not JsonObject series
            || Int(series, "id") is not { } id)
            return new(AddResult.NotFound, "This show isn't in Sonarr any more.");
        var title = Text(series, "title") ?? "This show";

        // Switch the chosen seasons on, leaving the others as they are, and send the whole series back
        var wanted = seasons.ToHashSet();
        var found = new List<int>();
        foreach (var season in (series["seasons"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (Int(season, "seasonNumber") is not { } n || !wanted.Contains(n)) continue;
            season["monitored"] = true;
            found.Add(n);
        }
        if (found.Count == 0) return new(AddResult.NotFound, $"Sonarr doesn't list those seasons of {title} yet.");
        series["monitored"] = true;
        await client.PutAsync($"series/{id}", series, ct);

        // Monitoring alone only catches new releases; a search looks for what's already out
        foreach (var n in found.Order())
            await client.PostAsync("command", new JsonObject { ["name"] = "SeasonSearch", ["seriesId"] = id, ["seasonNumber"] = n }, ct);

        log.LogInformation("Asked Sonarr for more of TVDB show {TvdbId}: seasons {Seasons}", tvdbId, string.Join(", ", found.Order()));
        return new(AddResult.Added, $"Requested {SeasonsText(found)} of {title}.");
    }

    private static async Task<AddOutcome> PostAddAsync(ArrClient client, string path, JsonObject body, string title, CancellationToken ct)
    {
        var (status, response) = await client.PostAsync(path, body, ct);
        if (status != HttpStatusCode.BadRequest) return new(AddResult.Added, $"Requested {title}.");

        // Validation failures: [{ "errorMessage": "This movie has already been added", "errorCode": "MovieExistsValidator" }]
        var error = ArrClient.ErrorText(response) ?? "";
        var exists = error.Contains("already", StringComparison.OrdinalIgnoreCase)
                     || (response as JsonArray)?.Any(e => Text(e, "errorCode")?.Contains("Exists", StringComparison.Ordinal) == true) == true;
        return exists
            ? new(AddResult.AlreadyRequested, $"{title} was already requested.")
            : new(AddResult.Failed, error.Length > 0 ? error : "The request was refused.");
    }

    /// <summary>The saved quality profile and root folder, or sensible ones if they are not set or gone.</summary>
    private async Task<(int Profile, string Root)> ChoicesAsync(ArrApp app, CancellationToken ct)
    {
        var s = settings.Current;
        var options = await GetOptionsAsync(app, ct);
        var kind = app == ArrApp.Radarr ? LibraryKind.Movies : LibraryKind.TvShows;
        var libraries = (await folders.GetAllAsync(ct)).Where(f => f.Kind == kind).Select(f => f.Path);

        var profile = ArrRules.PickProfile(options.Profiles, app == ArrApp.Radarr ? s.RadarrQualityProfileId : s.SonarrQualityProfileId)
                      ?? throw new ArrException($"{ArrRules.Name(app)} has no quality profiles.");
        var root = ArrRules.PickRootFolder(options.RootFolders, app == ArrApp.Radarr ? s.RadarrRootFolder : s.SonarrRootFolder, libraries)
                   ?? throw new ArrException($"Add a root folder in {ArrRules.Name(app)} first (Settings, Media Management).");
        return (profile.Id, root.Path);
    }

    // ------------------------------------------------------------------ language rules

    public async Task<string> SetUpLanguageRulesAsync(ArrApp app, CancellationToken ct = default)
    {
        var name = ArrRules.Name(app);
        var client = Client(app);
        var s = settings.Current;

        // Sonarr v3 has no custom formats (it had release profiles instead)
        if (await client.GetOptionalAsync("customformat", ct) is not JsonArray existing)
            throw new ArrException($"This version of {name} has no custom formats. Language rules need Sonarr v4, or Radarr v3 or newer.");

        // Formats: update ours in place by name, add the missing ones, never touch anyone else's
        var formats = LanguageRules.Formats(s.DownloadSubtitleLanguage);
        int added = 0, updated = 0;
        foreach (var format in formats)
        {
            var body = FormatBody(format);
            if (existing.FirstOrDefault(f => Text(f, "name") == format.Name) is { } match && Int(match, "id") is { } id)
            {
                body["id"] = id;
                await client.PutAsync($"customformat/{id}", body, ct);
                updated++;
            }
            else
            {
                var (status, response) = await client.PostAsync("customformat", body, ct);
                if (status == HttpStatusCode.BadRequest)
                    throw new ArrException($"{name} refused the format {format.Name}: {ArrClient.ErrorText(response) ?? "no reason given"}");
                added++;
            }
        }

        // Profiles: a copy of the chosen profile per original language, scoring every custom format
        var allFormats = (await client.GetAsync("customformat", ct) as JsonArray ?? [])
            .Select(f => (Id: Int(f, "id") ?? 0, Name: Text(f, "name") ?? "")).Where(f => f.Id > 0).ToList();
        var profiles = (await client.GetAsync("qualityprofile", ct) as JsonArray ?? []).OfType<JsonObject>().ToList();
        var choices = profiles.Select(p => new ArrProfile(Int(p, "id") ?? 0, Text(p, "name") ?? "")).Where(p => !LanguageRules.IsOurs(p.Name)).ToList();
        var basis = ArrRules.PickProfile(choices, app == ArrApp.Radarr ? s.RadarrQualityProfileId : s.SonarrQualityProfileId)
                    ?? throw new ArrException($"{name} has no quality profile to copy.");
        var basisBody = profiles.First(p => Int(p, "id") == basis.Id);

        foreach (var language in LanguageRules.ProfileLanguages)
        {
            var target = LanguageRules.Profile(language, s.DownloadAudio, s.DownloadSubtitleLanguage);
            var current = profiles.FirstOrDefault(p => Text(p, "name") == target.Name);
            var body = (JsonObject)(current ?? basisBody).DeepClone();
            if (current is null) body.Remove("id");
            body["name"] = target.Name;
            body["minFormatScore"] = 0;
            var oldScores = (body["formatItems"] as JsonArray ?? []).ToDictionary(i => Int(i, "format") ?? 0, i => Int(i, "score") ?? 0);
            body["formatItems"] = new JsonArray(allFormats.Select(f => (JsonNode?)new JsonObject
            {
                ["format"] = f.Id,
                ["name"] = f.Name,
                ["score"] = LanguageRules.IsOurs(f.Name) ? target.Scores.GetValueOrDefault(f.Name) : oldScores.GetValueOrDefault(f.Id),
            }).ToArray());
            // Radarr profiles also filter by the language Radarr reads from a name, which it guesses as English
            // when there is no tag; Any leaves the decision to the formats above
            if (body.ContainsKey("language")) body["language"] = new JsonObject { ["id"] = -1, ["name"] = "Any" };

            if (current is not null && Int(current, "id") is { } id) await client.PutAsync($"qualityprofile/{id}", body, ct);
            else
            {
                var (status, response) = await client.PostAsync("qualityprofile", body, ct);
                if (status == HttpStatusCode.BadRequest)
                    throw new ArrException($"{name} refused the profile {target.Name}: {ArrClient.ErrorText(response) ?? "no reason given"}");
            }
        }

        log.LogInformation("Language rules in {App}: {Added} format(s) added, {Updated} updated, profiles based on {Basis}", name, added, updated, basis.Name);
        var languages = string.Join(", ", LanguageRules.ProfileLanguages.Select(ReleaseLanguageHints.NameOf).SkipLast(1))
                        + " and " + ReleaseLanguageHints.NameOf(LanguageRules.ProfileLanguages[^1]);
        return $"Language rules are set up in {name}: profiles for {languages} titles, copied from {basis.Name}.";
    }

    private static JsonObject FormatBody(LanguageFormat format) => new()
    {
        ["name"] = format.Name,
        ["includeCustomFormatWhenRenaming"] = false,
        ["specifications"] = new JsonArray(format.Conditions.Select(c => (JsonNode?)new JsonObject
        {
            ["name"] = c.Name,
            ["implementation"] = "ReleaseTitleSpecification",
            ["negate"] = c.Negate,
            ["required"] = true,
            ["fields"] = new JsonArray(new JsonObject { ["name"] = "value", ["value"] = c.Regex }),
        }).ToArray()),
    };

    // ------------------------------------------------------------------ picking a release

    public async Task<IReadOnlyList<ReleaseInfo>> FindReleasesAsync(ArrApp app, int id, int? season, RequestOptions? options = null,
                                                                   CancellationToken ct = default)
    {
        var client = Client(app);
        var path = app == ArrApp.Radarr
            ? $"release?movieId={await MovieIdAsync(client, id, options, ct)}"
            : $"release?seriesId={await SeriesIdAsync(client, id, options, ct)}&seasonNumber={season ?? 1}";

        var releases = await Client(app, search: true).GetAsync(path, ct) as JsonArray ?? [];
        log.LogInformation("{App} found {Count} release(s) to pick from", ArrRules.Name(app), releases.Count);
        return releases.Select(Release).Where(r => r.Guid.Length > 0)
            .OrderBy(r => r.IsRejected).ThenByDescending(r => r.CustomFormatScore).ThenByDescending(r => r.Seeders ?? 0)
            .ToList();
    }

    /// <summary>Radarr's id for a movie, adding it quietly (no search, unmonitored) when it isn't there yet.</summary>
    private async Task<int> MovieIdAsync(ArrClient client, int tmdbId, RequestOptions? options, CancellationToken ct)
    {
        if ((await client.GetAsync($"movie?tmdbId={tmdbId}", ct) as JsonArray)?.FirstOrDefault() is { } movie && Int(movie, "id") is { } id)
            return id;
        if (await client.GetOptionalAsync($"movie/lookup/tmdb?tmdbId={tmdbId}", ct) is not JsonObject lookup)
            throw new ArrException("Radarr couldn't find this movie.");
        await PrepareNewMovieAsync(lookup, options, search: false, ct);
        return await PostNewAsync(client, "movie", lookup, ct);
    }

    /// <summary>Sonarr's id for a show, adding it quietly (no search, nothing monitored) when it isn't there yet.</summary>
    private async Task<int> SeriesIdAsync(ArrClient client, int tvdbId, RequestOptions? options, CancellationToken ct)
    {
        if ((await client.GetAsync($"series?tvdbId={tvdbId}", ct) as JsonArray)?.FirstOrDefault() is { } series && Int(series, "id") is { } id)
            return id;
        if ((await client.GetAsync($"series/lookup?term=tvdb:{tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not JsonObject lookup)
            throw new ArrException("Sonarr couldn't find this show.");
        foreach (var season in (lookup["seasons"] as JsonArray ?? []).OfType<JsonObject>()) season["monitored"] = false;
        var (profile, root) = await ChoicesAsync(ArrApp.Sonarr, ct);
        lookup["rootFolderPath"] = root;
        await PrepareNewSeriesAsync(client, lookup, options?.ProfileId ?? profile, ct, options?.Anime == true, search: false);
        return await PostNewAsync(client, "series", lookup, ct);
    }

    private static async Task<int> PostNewAsync(ArrClient client, string path, JsonObject body, CancellationToken ct)
    {
        var (status, response) = await client.PostAsync(path, body, ct);
        if (status == HttpStatusCode.BadRequest) throw new ArrException(ArrClient.ErrorText(response) ?? "The request was refused.");
        return Int(response, "id") ?? throw new ArrException("The new title didn't come back with an id.");
    }

    private static ReleaseInfo Release(JsonNode? r) => new(
        Text(r, "guid") ?? "",
        Int(r, "indexerId") ?? 0,
        Text(r, "title") ?? "Untitled release",
        Text(r, "indexer") ?? "",
        Long(r, "size") ?? 0,
        Int(r, "seeders"),
        Text(r?["quality"]?["quality"], "name"),
        Int(r, "customFormatScore") ?? 0,
        (r?["languages"] as JsonArray ?? []).Select(l => Text(l, "name")).OfType<string>().ToList(),
        (r?["rejections"] as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var t) ? t : Text(x, "reason"))
            .OfType<string>().ToList(),
        DateTime.TryParse(Text(r, "publishDate"), CultureInfo.InvariantCulture,
                          DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null);

    public async Task<AddOutcome> GrabReleaseAsync(ArrApp app, int id, int? season, ReleaseInfo release, CancellationToken ct = default)
    {
        var client = Client(app);
        var (status, response) = await client.PostAsync("release", new JsonObject { ["guid"] = release.Guid, ["indexerId"] = release.IndexerId }, ct);
        if (status == HttpStatusCode.BadRequest)
            return new(AddResult.Failed, ArrClient.ErrorText(response) ?? $"{ArrRules.Name(app)} couldn't download that release.");

        // Monitor what was picked, so Radarr or Sonarr imports it and looks after it from now on
        if (app == ArrApp.Radarr)
        {
            if ((await client.GetAsync($"movie?tmdbId={id}", ct) as JsonArray)?.FirstOrDefault() is JsonObject movie && Int(movie, "id") is { } movieId
                && !Bool(movie, "monitored"))
            {
                movie["monitored"] = true;
                await client.PutAsync($"movie/{movieId}", movie, ct);
            }
        }
        else if ((await client.GetAsync($"series?tvdbId={id}", ct) as JsonArray)?.FirstOrDefault() is JsonObject series && Int(series, "id") is { } seriesId)
        {
            series["monitored"] = true;
            foreach (var s in (series["seasons"] as JsonArray ?? []).OfType<JsonObject>())
                if (Int(s, "seasonNumber") == (season ?? 1)) s["monitored"] = true;
            await client.PutAsync($"series/{seriesId}", series, ct);
        }

        log.LogInformation("Picked a release by hand in {App} ({Size} bytes, score {Score})", ArrRules.Name(app), release.Size, release.CustomFormatScore);
        return new(AddResult.Added, $"Downloading {release.Title}");
    }

    // ------------------------------------------------------------------ replacing a download

    public async Task<AddOutcome> ReplaceDownloadAsync(ArrApp app, string downloadId, CancellationToken ct = default)
    {
        var name = ArrRules.Name(app);
        var client = Client(app);
        var page = await client.GetAsync($"history?page=1&pageSize=100&downloadId={Uri.EscapeDataString(downloadId)}", ct);
        var records = (page?["records"] as JsonArray ?? page as JsonArray ?? []).ToList();
        var grabs = records.Where(r => r?["eventType"]?.ToString() is "grabbed" or "1").ToList();
        var imports = records.Where(IsImport).ToList();
        if (grabs.Count == 0) return new(AddResult.NotFound, $"{name} no longer has the history of that download, so it can't look for another one.");

        // Failed: Radarr or Sonarr blocklists this release so it isn't picked again
        foreach (var id in grabs.Select(g => Int(g, "id")).OfType<int>().Distinct())
            await client.PostAsync($"history/failed/{id}", new JsonObject(), ct);

        if (app == ArrApp.Radarr)
        {
            var movieIds = records.Select(r => Int(r, "movieId")).OfType<int>().Distinct().ToList();
            var paths = imports.Select(i => Text(i?["data"], "importedPath")).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var movieId in movieIds)
                foreach (var file in await client.GetAsync($"moviefile?movieId={movieId}", ct) as JsonArray ?? [])
                    if (Text(file, "path") is { } p && paths.Contains(p) && Int(file, "id") is { } fileId)
                        await client.DeleteAsync($"moviefile/{fileId}", ct);
            if (movieIds.Count > 0)
                await client.PostAsync("command", new JsonObject { ["name"] = "MoviesSearch", ["movieIds"] = new JsonArray(movieIds.Select(i => (JsonNode?)i).ToArray()) }, ct);
        }
        else
        {
            var episodeIds = imports.Select(i => Int(i, "episodeId")).OfType<int>().Distinct().ToList();
            var fileIds = new HashSet<int>();
            foreach (var episodeId in episodeIds)
                if (Int(await client.GetAsync($"episode/{episodeId}", ct), "episodeFileId") is > 0 and var fileId)
                    fileIds.Add(fileId);
            foreach (var fileId in fileIds) await client.DeleteAsync($"episodefile/{fileId}", ct);
            if (episodeIds.Count > 0)
                await client.PostAsync("command", new JsonObject { ["name"] = "EpisodeSearch", ["episodeIds"] = new JsonArray(episodeIds.Select(i => (JsonNode?)i).ToArray()) }, ct);
        }

        log.LogInformation("Replaced a download in {App}: {Grabs} grab(s) marked failed, {Imports} import(s) removed", name, grabs.Count, imports.Count);
        return new(AddResult.Added, $"Asked {name} for another release. The old one won't be picked again.");
    }

    // ------------------------------------------------------------------ cancel

    public async Task<CancelOutcome> CancelMovieAsync(int tmdbId, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Radarr)) return new(false, 0);
        var client = Client(ArrApp.Radarr);
        if ((await client.GetAsync($"movie?tmdbId={tmdbId}", ct) as JsonArray)?.FirstOrDefault() is not { } movie
            || Int(movie, "id") is not { } id)
            return new(false, 0);

        var stopped = await StopDownloadsAsync(client, $"queue/details?movieId={id}", ct);
        await client.DeleteAsync($"movie/{id}?deleteFiles=false&addImportExclusion=false", ct);
        log.LogInformation("Cancelled the Radarr request for TMDB movie {TmdbId} ({Stopped} download(s) stopped)", tmdbId, stopped);
        return new(true, stopped);
    }

    public async Task<CancelOutcome> CancelSeriesAsync(int tvdbId, CancellationToken ct = default)
    {
        if (!IsConfigured(ArrApp.Sonarr)) return new(false, 0);
        var client = Client(ArrApp.Sonarr);
        if ((await client.GetAsync($"series?tvdbId={tvdbId}", ct) as JsonArray)?.FirstOrDefault() is not JsonObject series
            || Int(series, "id") is not { } id)
            return new(false, 0);

        // Anything in the queue isn't finished, so it belongs to a season being stopped
        var stopped = await StopDownloadsAsync(client, $"queue/details?seriesId={id}", ct);

        if ((Int(series["statistics"], "episodeFileCount") ?? 0) == 0)
        {
            await client.DeleteAsync($"series/{id}?deleteFiles=false&addImportListExclusion=false", ct);
            log.LogInformation("Cancelled the Sonarr request for TVDB show {TvdbId} ({Stopped} download(s) stopped)", tvdbId, stopped);
            return new(true, stopped);
        }

        // Some of it is downloaded: keep the series (Sonarr looks after those files) and switch off only the
        // seasons that aren't finished. Sonarr unmonitors their episodes to match.
        var unfinished = new List<int>();
        foreach (var season in (series["seasons"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (!Bool(season, "monitored") || IsFinished(season) || Int(season, "seasonNumber") is not { } n) continue;
            season["monitored"] = false;
            unfinished.Add(n);
        }
        if (unfinished.Count > 0) await client.PutAsync($"series/{id}", series, ct);
        log.LogInformation("Stopped seasons {Seasons} of TVDB show {TvdbId} in Sonarr ({Stopped} download(s) stopped)",
                           string.Join(", ", unfinished), tvdbId, stopped);
        return new(true, stopped, unfinished);
    }

    /// <summary>Every monitored episode that has aired has a file (a season with none aired yet isn't finished).</summary>
    private static bool IsFinished(JsonNode season)
    {
        var stats = season["statistics"];
        var wanted = Int(stats, "episodeCount") ?? 0;
        return wanted > 0 && (Int(stats, "episodeFileCount") ?? 0) >= wanted;
    }

    /// <summary>
    /// Removes queue items and their downloads in the download client, without blocklisting the release
    /// (it wasn't bad, the user just changed their mind).
    /// </summary>
    private static async Task<int> StopDownloadsAsync(ArrClient client, string queuePath, CancellationToken ct)
    {
        var ids = (await client.GetAsync(queuePath, ct) as JsonArray ?? [])
            .Select(r => Int(r, "id")).OfType<int>().Distinct().ToList();
        foreach (var queueId in ids)
            await client.DeleteAsync($"queue/{queueId}?removeFromClient=true&blocklist=false", ct);
        return ids.Count;
    }

    // ------------------------------------------------------------------ requested

    // ------------------------------------------------------------------ forget (after Delete from library)

    public async Task<bool> ForgetAsync(ArrApp app, int? tmdbId, string folder, CancellationToken ct = default)
    {
        if (!IsConfigured(app)) return false;
        var client = Client(app);
        var movies = app == ArrApp.Radarr;
        var all = (await client.GetAsync(movies ? "movie" : "series", ct) as JsonArray ?? []).OfType<JsonObject>().ToList();

        // The folder is the surer match (two versions of a title can share a TMDB id); the id covers a movie
        // that sat loose in the library, where Radarr's folder for it doesn't exist
        var wanted = Path.TrimEndingDirectorySeparator(folder);
        var item = all.FirstOrDefault(x => Text(x, "path") is { } p
                                           && string.Equals(Path.TrimEndingDirectorySeparator(p), wanted, StringComparison.OrdinalIgnoreCase))
                   ?? (tmdbId is { } t ? all.FirstOrDefault(x => Int(x, "tmdbId") == t) : null);
        if (item is null || Int(item, "id") is not { } id) return false;

        var stopped = await StopDownloadsAsync(client, $"queue/details?{(movies ? "movieId" : "seriesId")}={id}", ct);
        await client.DeleteAsync(movies ? $"movie/{id}?deleteFiles=false&addImportExclusion=false"
                                        : $"series/{id}?deleteFiles=false&addImportListExclusion=false", ct);
        log.LogInformation("Removed {Kind} {Id} from {App} after it was deleted from the library ({Stopped} download(s) stopped)",
                           movies ? "movie" : "show", id, ArrRules.Name(app), stopped);
        return true;
    }

    public async Task<RequestedIds> GetRequestedIdsAsync(CancellationToken ct = default)
    {
        var movies = IsConfigured(ArrApp.Radarr) ? await TmdbIdsAsync(ArrApp.Radarr, "movie", ct) : [];
        var shows = IsConfigured(ArrApp.Sonarr) ? await TmdbIdsAsync(ArrApp.Sonarr, "series", ct) : [];
        return new RequestedIds(movies, shows);
    }

    private async Task<HashSet<int>> TmdbIdsAsync(ArrApp app, string path, CancellationToken ct) =>
        (await Client(app).GetAsync(path, ct) as JsonArray ?? [])
            .Select(x => Int(x, "tmdbId")).OfType<int>().Where(id => id > 0).ToHashSet();

    // ------------------------------------------------------------------ queue and history

    public async Task<IReadOnlyList<QueueItem>> GetQueueAsync(CancellationToken ct = default)
    {
        var items = new List<QueueItem>();
        if (IsConfigured(ArrApp.Radarr))
        {
            var page = await Client(ArrApp.Radarr).GetAsync("queue?page=1&pageSize=100&includeMovie=true", ct);
            foreach (var r in page?["records"] as JsonArray ?? [])
            {
                var movie = r?["movie"];
                var year = Int(movie, "year");
                var title = Text(movie, "title") ?? Text(r, "title") ?? "Movie";
                items.Add(new QueueItem(ArrApp.Radarr, Int(movie, "tmdbId"), null,
                    year is > 0 ? $"{title} ({year})" : title, null,
                    Progress(r), QueueStatus(r), TimeLeft(r), Problem(r)));
            }
        }
        if (IsConfigured(ArrApp.Sonarr))
        {
            var page = await Client(ArrApp.Sonarr).GetAsync("queue?page=1&pageSize=100&includeSeries=true&includeEpisode=true", ct);
            foreach (var r in page?["records"] as JsonArray ?? [])
            {
                var series = r?["series"];
                var episode = r?["episode"];
                var code = Int(episode, "seasonNumber") is { } season && Int(episode, "episodeNumber") is { } number
                    ? ArrRules.EpisodeCode(season, number) : null;
                items.Add(new QueueItem(ArrApp.Sonarr, Int(series, "tmdbId"), Int(series, "tvdbId"),
                    Text(series, "title") ?? Text(r, "title") ?? "Episode", code,
                    Progress(r), QueueStatus(r), TimeLeft(r), Problem(r)));
            }
        }
        return items;
    }

    public async Task<IReadOnlyList<ImportedItem>> GetImportsSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        var date = Uri.EscapeDataString(sinceUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        var items = new List<ImportedItem>();

        if (IsConfigured(ArrApp.Radarr))
        {
            var list = await Client(ArrApp.Radarr).GetAsync($"history/since?date={date}&includeMovie=true", ct) as JsonArray ?? [];
            foreach (var h in list.Where(IsImport))
                items.Add(new ImportedItem(ArrApp.Radarr, Int(h, "id") ?? 0,
                    Text(h?["movie"], "title") ?? Text(h, "sourceTitle") ?? "A movie", null, Date(h),
                    Text(h?["data"], "importedPath"), Text(h, "downloadId"), Text(h?["movie"]?["originalLanguage"], "name")));
        }
        if (IsConfigured(ArrApp.Sonarr))
        {
            var list = await Client(ArrApp.Sonarr).GetAsync($"history/since?date={date}&includeSeries=true&includeEpisode=true", ct) as JsonArray ?? [];
            foreach (var h in list.Where(IsImport))
            {
                var episode = h?["episode"];
                var code = Int(episode, "seasonNumber") is { } season && Int(episode, "episodeNumber") is { } number
                    ? ArrRules.EpisodeCode(season, number) : null;
                items.Add(new ImportedItem(ArrApp.Sonarr, Int(h, "id") ?? 0,
                    Text(h?["series"], "title") ?? Text(h, "sourceTitle") ?? "An episode", code, Date(h),
                    Text(h?["data"], "importedPath"), Text(h, "downloadId"), Text(h?["series"]?["originalLanguage"], "name")));
            }
        }
        return items.OrderByDescending(i => i.DateUtc).ToList();
    }

    // "downloadFolderImported" (3 in both apps' enums, for a version that sends numbers)
    private static bool IsImport(JsonNode? h) =>
        h?["eventType"]?.ToString() is "downloadFolderImported" or "3";

    // ------------------------------------------------------------------ helpers

    private string? Key(ArrApp app) => app == ArrApp.Radarr ? settings.Current.RadarrApiKey : settings.Current.SonarrApiKey;

    /// <param name="search">For release searches, which go out to every indexer and get a longer timeout.</param>
    private ArrClient Client(ArrApp app, bool search = false)
    {
        var key = Key(app);
        if (string.IsNullOrWhiteSpace(key)) throw new ArrException($"Set up {ArrRules.Name(app)} in Settings first.");
        var url = ArrRules.NormalizeUrl(app == ArrApp.Radarr ? settings.Current.RadarrUrl : settings.Current.SonarrUrl)
                  ?? ArrRules.DefaultUrl(app);
        return new ArrClient(http.CreateClient(search ? SearchHttpClientName : HttpClientName), app, url, key.Trim());
    }

    private static double Progress(JsonNode? record)
    {
        var size = Double(record, "size") ?? 0;
        var left = Double(record, "sizeleft") ?? size;
        return size > 0 ? Math.Clamp(1 - left / size, 0, 1) : 0;
    }

    /// <summary>The line under the button while downloading: time left, or the step when it isn't plain downloading.</summary>
    private static string? QueueDetail(JsonNode? record)
    {
        var status = QueueStatus(record);
        return status == "Downloading" ? ArrRules.TimeLeftText(TimeLeft(record)) : status;
    }

    /// <summary>Wording for a queue record, preferring the import step once the download itself is done.</summary>
    public static string QueueStatus(JsonNode? record)
    {
        switch (Text(record, "trackedDownloadState"))
        {
            case "importPending": return "Waiting to import";
            case "importing": return "Importing";
            case "imported": return "Imported";
            case "failedPending" or "failed": return "Failed";
        }
        return Text(record, "status")?.ToLowerInvariant() switch
        {
            "queued" => "Queued",
            "paused" => "Paused",
            "delay" => "Waiting",
            "completed" => "Finishing",
            "failed" => "Failed",
            _ => "Downloading",
        };
    }

    private static string? Problem(JsonNode? record)
    {
        if (Text(record, "trackedDownloadStatus") is not ("warning" or "error")) return null;
        var message = (record?["statusMessages"] as JsonArray)?
            .SelectMany(m => m?["messages"] as JsonArray ?? [])
            .Select(m => m?.ToString())
            .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        return message ?? Text(record, "errorMessage") ?? "Needs attention in " + (record?["movie"] is null ? "Sonarr" : "Radarr");
    }

    private static TimeSpan? TimeLeft(JsonNode? record) =>
        TimeSpan.TryParse(Text(record, "timeleft"), CultureInfo.InvariantCulture, out var t) ? t : null;

    private static DateTime Date(JsonNode? record) =>
        DateTime.TryParse(Text(record, "date"), CultureInfo.InvariantCulture,
                          DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)
            ? d : DateTime.UtcNow;

    private static string ShortVersion(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : version;
    }

    private static string? Text(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static int? Int(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;

    private static long? Long(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<long>(out var l) ? l : null;

    private static double? Double(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    private static bool Bool(JsonNode? node, string name) =>
        node?[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}
