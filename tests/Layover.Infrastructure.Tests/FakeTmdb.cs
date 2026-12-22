using Layover.Core.Services;
using Layover.Infrastructure.Metadata;

namespace Layover.Infrastructure.Tests;

/// <summary>An in memory TMDB for metadata tests. Records every call.</summary>
public sealed class FakeTmdbApi : ITmdbApi
{
    public bool IsConfigured { get; set; } = true;
    public bool Online { get; set; } = true;
    public bool FailEveryRequest { get; set; }

    public List<TmdbSearchResult> Movies { get; } = [];
    public List<TmdbSearchResult> Shows { get; } = [];
    public Dictionary<int, TmdbMovieDetails> MovieDetails { get; } = [];
    public Dictionary<int, TmdbShowDetails> ShowDetails { get; } = [];
    public Dictionary<(int Show, int Season), TmdbSeasonDetails> Seasons { get; } = [];

    public List<string> Calls { get; } = [];

    public Task<bool> TestConnectionAsync(CancellationToken ct)
    {
        Calls.Add("test");
        return Task.FromResult(Online);
    }

    public Task<TmdbConnection> CheckConnectionAsync(string? apiKeyToTry, CancellationToken ct)
    {
        Calls.Add(apiKeyToTry is null ? "check" : $"check {apiKeyToTry}");
        return Task.FromResult(!IsConfigured && apiKeyToTry is null ? TmdbConnection.NoKey
                               : Online ? TmdbConnection.Connected : TmdbConnection.Unreachable);
    }

    public Task<IReadOnlyList<TmdbSearchResult>> SearchMoviesAsync(string query, int? year, CancellationToken ct) =>
        Search("search-movie", Movies, query, year);

    public Task<IReadOnlyList<TmdbSearchResult>> SearchTvAsync(string query, int? year, CancellationToken ct) =>
        Search("search-tv", Shows, query, year);

    public Task<TmdbMovieDetails?> GetMovieAsync(int tmdbId, CancellationToken ct) =>
        Get($"movie {tmdbId}", MovieDetails.GetValueOrDefault(tmdbId));

    public Task<TmdbShowDetails?> GetShowAsync(int tmdbId, CancellationToken ct) =>
        Get($"show {tmdbId}", ShowDetails.GetValueOrDefault(tmdbId));

    public Task<TmdbSeasonDetails?> GetSeasonAsync(int showTmdbId, int seasonNumber, CancellationToken ct) =>
        Get($"season {showTmdbId}/{seasonNumber}", Seasons.GetValueOrDefault((showTmdbId, seasonNumber)));

    // Like TMDB: a word match on the title, and the year filter is strict
    private Task<IReadOnlyList<TmdbSearchResult>> Search(string call, List<TmdbSearchResult> source, string query, int? year)
    {
        Calls.Add($"{call} {query} {year}".TrimEnd());
        if (FailEveryRequest) throw new HttpRequestException("Connection reset");
        IReadOnlyList<TmdbSearchResult> hits = source
            .Where(r => r.Title.Contains(query, StringComparison.OrdinalIgnoreCase) && (year is null || r.Year == year))
            .ToList();
        return Task.FromResult(hits);
    }

    private Task<T?> Get<T>(string call, T? value)
    {
        Calls.Add(call);
        if (FailEveryRequest) throw new HttpRequestException("Connection reset");
        return Task.FromResult(value);
    }
}

/// <summary>Pretends to download: returns a fake local path without touching disk, unless told to fail.</summary>
public sealed class FakeImageCache : IImageCache
{
    public bool Fail { get; set; }
    public List<string> Downloads { get; } = [];

    public Task<string?> GetOrDownloadAsync(string? tmdbPath, string size, string category, int tmdbId, string fileName, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(tmdbPath) || Fail) return Task.FromResult<string?>(null);
        Downloads.Add($"{category}/{tmdbId}/{fileName} {size}");
        return Task.FromResult<string?>($@"C:\cache\{category}\{tmdbId}\{fileName}.jpg");
    }

    public long SizeInBytes() => 0;
    public long Clear() => 0;
}
