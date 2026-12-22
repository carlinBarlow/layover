using Layover.Core.Services;
using Microsoft.Extensions.Logging;
using TMDbLib.Client;
using TMDbLib.Objects.Exceptions;
using TMDbLib.Objects.Movies;
using TMDbLib.Objects.TvShows;

namespace Layover.Infrastructure.Metadata;

/// <summary><see cref="ITmdbApi"/> over TMDbLib. The client is rebuilt if the API key or language changes.</summary>
public sealed class TmdbApi(ISettingsService settings, ILogger<TmdbApi> log) : ITmdbApi
{
    private static readonly TimeSpan ConnectionTestTimeout = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private TMDbClient? _client;
    private (string Key, string Language) _clientFor;

    public bool IsConfigured => settings.TmdbApiKey is not null;

    public async Task<bool> TestConnectionAsync(CancellationToken ct) =>
        await CheckConnectionAsync(null, ct) == TmdbConnection.Connected;

    public async Task<TmdbConnection> CheckConnectionAsync(string? apiKeyToTry, CancellationToken ct)
    {
        var trying = !string.IsNullOrWhiteSpace(apiKeyToTry);
        if (!trying && !IsConfigured) return TmdbConnection.NoKey;

        // A key that isn't saved yet gets its own short lived client, so the shared one keeps the saved key
        using var temporary = trying ? new TMDbClient(apiKeyToTry!.Trim()) : null;
        try
        {
            // The configuration call needs a valid key, so it checks both the network and the key.
            // TMDbLib's version takes no token, hence WaitAsync (a captive portal can otherwise hang it).
            await (temporary ?? Client()).GetConfigAsync().WaitAsync(ConnectionTestTimeout, ct);
            return TmdbConnection.Connected;
        }
        catch (TMDbAuthenticationException)
        {
            log.LogInformation("TMDB rejected the API key");
            return TmdbConnection.KeyRejected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogInformation("TMDB is not reachable: {Reason}", ex.Message);
            return TmdbConnection.Unreachable;
        }
    }

    public async Task<IReadOnlyList<TmdbSearchResult>> SearchMoviesAsync(string query, int? year, CancellationToken ct)
    {
        // Positional arguments pick the overload without a language parameter (DefaultLanguage applies)
        var results = await Client().SearchMovieAsync(query, 0, false, year ?? 0, null, 0, ct);
        return results?.Results?
            .Select(r => new TmdbSearchResult(r.Id, r.Title ?? "", r.OriginalTitle, r.ReleaseDate?.Year, r.Overview, r.PosterPath))
            .ToList() ?? [];
    }

    public async Task<IReadOnlyList<TmdbSearchResult>> SearchTvAsync(string query, int? year, CancellationToken ct)
    {
        var results = await Client().SearchTvShowAsync(query, 0, false, year ?? 0, 0, ct);
        return results?.Results?
            .Select(r => new TmdbSearchResult(r.Id, r.Name ?? "", r.OriginalName, r.FirstAirDate?.Year, r.Overview, r.PosterPath))
            .ToList() ?? [];
    }

    public async Task<TmdbMovieDetails?> GetMovieAsync(int tmdbId, CancellationToken ct)
    {
        var m = await Client().GetMovieAsync(tmdbId, MovieMethods.ReleaseDates, ct);
        if (m is null) return null;

        // US certification ("PG-13"); TMDB lists one entry per release type, often several blank
        var certification = m.ReleaseDates?.Results?
            .FirstOrDefault(r => r.Iso_3166_1 == "US")?.ReleaseDates?
            .Select(d => d.Certification)
            .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));

        return new TmdbMovieDetails(
            m.Id, m.Title ?? "", m.OriginalTitle, m.ReleaseDate?.Year, Blank(m.Overview), Blank(m.Tagline),
            m.Runtime is > 0 ? m.Runtime : null,
            m.Genres?.Select(g => g.Name).OfType<string>().ToList() ?? [],
            m.VoteAverage > 0 ? m.VoteAverage : null,
            certification, m.PosterPath, m.BackdropPath);
    }

    public async Task<TmdbShowDetails?> GetShowAsync(int tmdbId, CancellationToken ct)
    {
        var s = await Client().GetTvShowAsync(tmdbId, TvShowMethods.ContentRatings, null, null, ct);
        if (s is null) return null;

        var rating = s.ContentRatings?.Results?.FirstOrDefault(r => r.Iso_3166_1 == "US")?.Rating;

        return new TmdbShowDetails(
            s.Id, s.Name ?? "", s.FirstAirDate?.Year, Blank(s.Overview),
            s.Genres?.Select(g => g.Name).OfType<string>().ToList() ?? [],
            s.VoteAverage > 0 ? s.VoteAverage : null,
            Blank(rating), s.PosterPath, s.BackdropPath);
    }

    public async Task<TmdbSeasonDetails?> GetSeasonAsync(int showTmdbId, int seasonNumber, CancellationToken ct)
    {
        var season = await Client().GetTvSeasonAsync(showTmdbId, seasonNumber, TvSeasonMethods.Undefined, null, null, ct);
        if (season is null) return null;

        var episodes = season.Episodes?
            .Select(e => new TmdbEpisodeDetails(
                e.EpisodeNumber, Blank(e.Name), Blank(e.Overview),
                e.AirDate is { } d ? DateOnly.FromDateTime(d) : null,
                e.Runtime is > 0 ? e.Runtime : null,
                e.StillPath))
            .ToList() ?? [];

        return new TmdbSeasonDetails(season.SeasonNumber, Blank(season.Name), Blank(season.Overview), season.PosterPath, episodes);
    }

    private TMDbClient Client()
    {
        var key = settings.TmdbApiKey ?? throw new InvalidOperationException("No TMDB API key is set.");
        var language = settings.Current.MetadataLanguage;

        lock (_lock)
        {
            if (_client is null || _clientFor != (key, language))
            {
                _client = new TMDbClient(key) { DefaultLanguage = language, Timeout = TimeSpan.FromSeconds(20) };
                _clientFor = (key, language);
            }
            return _client;
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
