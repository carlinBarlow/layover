using Layover.Core.Models;

namespace Layover.Core.Services;

/// <summary>
/// Read only queries behind the browsing pages. Returns flat records with watch progress already joined in,
/// so pages never touch EF entities. Missing files are left out; items on an unplugged drive are kept and flagged.
/// </summary>
public interface ILibraryReader
{
    Task<IReadOnlyList<PosterCardInfo>> GetMoviesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PosterCardInfo>> GetShowsAsync(CancellationToken ct = default);
    Task<HomeInfo> GetHomeAsync(CancellationToken ct = default);

    /// <summary>Null if the movie no longer exists (removed with its library).</summary>
    Task<MovieDetailInfo?> GetMovieAsync(int id, CancellationToken ct = default);

    /// <summary>Null if the show no longer exists.</summary>
    Task<SeriesDetailInfo?> GetSeriesAsync(int id, CancellationToken ct = default);

    /// <summary>What the player needs to open a movie or episode. Null if it no longer exists.</summary>
    Task<PlayableInfo?> GetPlayableAsync(MediaKind kind, int id, CancellationToken ct = default);

    /// <summary>The episode after this one, for auto play (see <see cref="NextUp.After"/>). Null after the last one.</summary>
    Task<UpNextInfo?> GetEpisodeAfterAsync(int episodeId, CancellationToken ct = default);

    /// <summary>The Flight Queue in order, as wide cards, with the time left to watch all of it.</summary>
    Task<FlightQueueInfo> GetFlightQueueAsync(CancellationToken ct = default);

    /// <summary>The user's collections (not the Flight Queue), by name.</summary>
    Task<IReadOnlyList<CollectionCardInfo>> GetCollectionsAsync(CancellationToken ct = default);

    /// <summary>A collection's movies and shows. Null if it was deleted.</summary>
    Task<CollectionDetailInfo?> GetCollectionAsync(int id, CancellationToken ct = default);

    /// <summary>Every movie, show and episode title, for global search (<see cref="LibrarySearch"/>).</summary>
    Task<IReadOnlyList<SearchEntry>> GetSearchEntriesAsync(CancellationToken ct = default);

    /// <summary>Every file in the library (not missing), for background work such as seek bar previews.</summary>
    Task<IReadOnlyList<MediaFileInfo>> GetMediaFilesAsync(CancellationToken ct = default);

    /// <summary>The library movie or show with this TMDB id (not missing), for Browse's "In library". Null when there is none.</summary>
    Task<int?> FindByTmdbIdAsync(LibraryItemKind kind, int tmdbId, CancellationToken ct = default);

    /// <summary>TMDB ids of every movie and show in the library (not missing), for Browse's "In library" badges.</summary>
    Task<LibraryTmdbIds> GetTmdbIdsAsync(CancellationToken ct = default);

    /// <summary>Watch history and dates for every matched movie and show (not missing), for recommendations.</summary>
    Task<IReadOnlyList<TasteFact>> GetTasteFactsAsync(CancellationToken ct = default);
}

public record LibraryTmdbIds(IReadOnlySet<int> Movies, IReadOnlySet<int> Shows);

/// <param name="MinutesLeft">Time left across the queue: runtimes minus progress. Items with no known runtime count as 0.</param>
public record FlightQueueInfo(IReadOnlyList<WideCardInfo> Items, int MinutesLeft);

/// <param name="PosterPaths">Up to four posters from the collection, for its cover.</param>
public record CollectionCardInfo(int Id, string Name, int ItemCount, IReadOnlyList<string> PosterPaths);

public record CollectionDetailInfo(int Id, string Name, IReadOnlyList<PosterCardInfo> Items);

/// <summary>One searchable title.</summary>
/// <param name="Title">The movie or show title; for an episode, its own title (or "Episode 3").</param>
/// <param name="Context">The year for movies and shows; "Show · S01E02" for an episode.</param>
/// <param name="SeriesId">The episode's show.</param>
public record SearchEntry(LibraryItemKind Kind, int Id, string Title, string? Context, string? ImagePath,
                          int? SeriesId = null, int SeasonNumber = 0);

/// <param name="Title">The movie title, or the show title for an episode.</param>
/// <param name="Subtitle">"S01E02 · Pilot" for an episode; null for a movie.</param>
/// <param name="IntroStartMs">The show's Skip Intro setting, for episodes; null when not set.</param>
/// <param name="IsAvailable">False when its drive is unplugged.</param>
/// <param name="InFlightQueue">Queued for a trip, so worth doing first.</param>
public record MediaFileInfo(MediaKind Kind, int Id, string FilePath, long FileSize, DateTime FileModifiedUtc,
                            DateTime DateAddedUtc, bool IsAvailable, bool InFlightQueue);

/// <param name="IsExtra">A trailer or featurette: played without saving progress or marking anything watched.</param>
public record PlayableInfo(MediaKind Kind, int Id, string FilePath, string Title, string? Subtitle, bool IsUnavailable,
                           long? IntroStartMs = null, long? IntroEndMs = null, bool IsExtra = false);

/// <summary>The "Up next" card at the end of an episode.</summary>
/// <param name="Heading">"S01E05 · Episode title".</param>
/// <param name="ImagePath">The episode's still, else the show's backdrop.</param>
public record UpNextInfo(int EpisodeId, string Heading, string? ImagePath);

public enum LibraryItemKind { Movie, Series, Episode }

/// <summary>A portrait card in a grid or row.</summary>
/// <param name="EpisodeCount">Episodes on disk, for shows; 0 for movies.</param>
/// <param name="Genres">"Action, Drama", from TMDB.</param>
/// <param name="IsStarted">A movie with a resume point, or a show with any episode watched or started.</param>
/// <param name="LastPlayedUtc">When it (or, for a show, any episode) was last played; null if never.</param>
public record PosterCardInfo(
    LibraryItemKind Kind, int Id, string Title, string SortTitle, int? Year, string? PosterPath, double? Rating,
    DateTime DateAddedUtc, bool IsUnavailable, bool IsWatched, double Progress, int EpisodeCount,
    string? Genres = null, bool IsStarted = false, DateTime? LastPlayedUtc = null);

/// <summary>A 16:9 card: Continue Watching and Recently Added Episodes.</summary>
/// <param name="Id">Movie or episode id.</param>
/// <param name="SeriesId">The episode's show, so a click can open it.</param>
public record WideCardInfo(
    LibraryItemKind Kind, int Id, int? SeriesId, string Title, string Subtitle, string? ImagePath,
    double Progress, bool IsUnavailable);

/// <param name="HasLibraries">False on first launch, before any folder is added.</param>
/// <param name="FlightQueue">The Flight Queue, in order.</param>
/// <param name="NextUp">For each show being watched, the next unwatched episode (shows with one in progress are in Continue Watching instead).</param>
public record HomeInfo(
    bool HasLibraries, IReadOnlyList<WideCardInfo> ContinueWatching, IReadOnlyList<WideCardInfo> NextUp,
    IReadOnlyList<PosterCardInfo> RecentMovies, IReadOnlyList<WideCardInfo> RecentEpisodes,
    IReadOnlyList<WideCardInfo> FlightQueue);

public record MovieDetailInfo(
    int Id, string Title, string? OriginalTitle, int? Year, string? Overview, string? Tagline, int? RuntimeMinutes,
    string? Genres, double? Rating, string? ContentRating, string? PosterPath, string? BackdropPath,
    string FilePath, long FileSize, MetadataStatus Status, bool IsUnavailable, bool IsMissing,
    bool IsWatched, double Progress, long PositionMs, string? VideoInfo, string? AudioInfo);

public record SeriesDetailInfo(
    int Id, string Title, int? Year, string? Overview, string? Genres, double? Rating, string? ContentRating,
    string? PosterPath, string? BackdropPath, string FolderPath, MetadataStatus Status, bool IsUnavailable,
    IReadOnlyList<SeasonInfo> Seasons, long? IntroStartMs = null, long? IntroEndMs = null, int? TmdbId = null);

/// <param name="Name">"Season 1", "Specials" for season 0, or TMDB's name.</param>
public record SeasonInfo(int Id, int SeasonNumber, string Name, string? PosterPath, IReadOnlyList<EpisodeInfo> Episodes);

/// <param name="Title">TMDB's title; null before metadata arrives (the page shows "Episode 3" instead).</param>
public record EpisodeInfo(
    int Id, int SeasonNumber, int EpisodeNumber, int? EpisodeNumberEnd, string? Title, string? Overview,
    DateOnly? AirDate, int? RuntimeMinutes, string? StillPath, string FilePath, bool IsWatched, double Progress);
