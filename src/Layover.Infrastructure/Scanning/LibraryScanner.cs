using System.Diagnostics;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Scanning;

public sealed class LibraryScanner(IDbContextFactory<LayoverDbContext> dbFactory, ILogger<LibraryScanner> log) : ILibraryScanner
{
    private const int ProgressEvery = 25;

    private int _scanning;   // 0 or 1, changed with Interlocked

    public bool IsScanning => Volatile.Read(ref _scanning) == 1;

    public event EventHandler<ScanProgress>? ProgressChanged;
    public event EventHandler<ScanSummary?>? ScanCompleted;

    public async Task<ScanSummary?> ScanAsync(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _scanning, 1, 0) != 0) return null;

        ScanSummary? summary = null;
        try
        {
            // Off the UI thread: walking folders and building rows can take a while on big libraries
            summary = await Task.Run(() => ScanAllAsync(ct), ct);
            return summary;
        }
        finally
        {
            Volatile.Write(ref _scanning, 0);
            ScanCompleted?.Invoke(this, summary);
        }
    }

    private async Task<ScanSummary> ScanAllAsync(CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        var counts = new Counts();
        Report("Starting scan", 0, 0, null);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var folders = await db.LibraryFolders.ToListAsync(ct);

        foreach (var folder in folders)
        {
            folder.IsAvailable = Directory.Exists(folder.Path);
            if (!folder.IsAvailable)
            {
                // Never mark items missing for an absent drive: they come back when it is plugged in
                counts.Unavailable++;
                log.LogWarning("Library folder not found, skipping: {Path}", folder.Path);
                continue;
            }

            try
            {
                if (folder.Kind == LibraryKind.Movies) await ScanMoviesAsync(folder, counts, ct);
                else await ScanTvAsync(folder, counts, ct);
                folder.LastScannedUtc = DateTime.UtcNow;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                counts.Failed++;
                log.LogError(ex, "Scanning {Path} failed", folder.Path);
            }
        }
        await db.SaveChangesAsync(ct);

        var summary = counts.ToSummary(timer.Elapsed);
        log.LogInformation(
            "Scan finished in {Elapsed:0.0}s: {Movies} movies and {Episodes} episodes added, {Updated} updated, " +
            "{Missing} missing, {Unparsed} unparsed, {Unavailable} libraries unavailable, {Failed} failed",
            summary.Duration.TotalSeconds, summary.MoviesAdded, summary.EpisodesAdded, summary.Updated,
            summary.Missing, summary.Unparsed, summary.UnavailableLibraries, summary.FailedLibraries);
        return summary;
    }

    // ---------------------------------------------------------------- Movies

    private async Task ScanMoviesAsync(LibraryFolder folder, Counts counts, CancellationToken ct)
    {
        var failedDirs = new List<string>();
        var files = FindVideos(new DirectoryInfo(folder.Path), failedDirs, ct);
        var videosPerDir = files
            .GroupBy(f => f.DirectoryName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var existing = await db.Movies
            .Where(m => m.LibraryFolderId == folder.Id)
            .ToDictionaryAsync(m => m.FilePath, StringComparer.OrdinalIgnoreCase, ct);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = files[i];
            seen.Add(file.FullName);

            if (existing.TryGetValue(file.FullName, out var movie))
            {
                if (Refresh(movie, file)) counts.Updated++;
            }
            else
            {
                var info = ParseMovieFile(file, folder.Path, videosPerDir);
                db.Movies.Add(new Movie
                {
                    LibraryFolderId = folder.Id,
                    FilePath = file.FullName,
                    FileSize = file.Length,
                    FileModifiedUtc = file.LastWriteTimeUtc,
                    Title = info.Title,
                    SortTitle = TitleHelper.MakeSortTitle(info.Title),
                    Year = info.Year,
                    TmdbId = info.TmdbId,
                    DateAddedUtc = now,
                    MetadataStatus = MetadataStatus.Pending,
                });
                counts.MoviesAdded++;
            }

            if ((i + 1) % ProgressEvery == 0) Report("Scanning Movies", i + 1, files.Count, file.Name);
        }
        Report("Scanning Movies", files.Count, files.Count, null);

        // Only trust "not seen" if the folder is still there: a drive unplugged mid scan looks like every file vanished
        if (Directory.Exists(folder.Path))
        {
            foreach (var movie in existing.Values)
            {
                if (movie.IsMissing || seen.Contains(movie.FilePath) || IsUnderAny(movie.FilePath, failedDirs)) continue;
                movie.IsMissing = true;
                counts.Missing++;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The movie's folder name is the best source ("Inception (2010)"), except for loose files in the library
    /// root or folders holding several movies, where each file name is used. A folder name without a year
    /// ("Heat") loses to a file name that has one ("Heat.1995.1080p").
    /// </summary>
    internal static MovieNameInfo ParseMovieFile(FileInfo file, string libraryRoot, IReadOnlyDictionary<string, int> videosPerDir)
    {
        var fromFile = MediaNameParser.ParseMovie(Path.GetFileNameWithoutExtension(file.Name));
        var dir = file.DirectoryName!;
        var isLoose = string.Equals(Path.TrimEndingDirectorySeparator(dir), Path.TrimEndingDirectorySeparator(libraryRoot),
            StringComparison.OrdinalIgnoreCase);
        if (isLoose || videosPerDir.GetValueOrDefault(dir) > 1) return fromFile;

        var fromFolder = MediaNameParser.ParseMovie(file.Directory!.Name);
        var tmdbId = fromFolder.TmdbId ?? fromFile.TmdbId;
        return fromFolder.Year is null && fromFile.Year is not null
            ? fromFile with { TmdbId = tmdbId }
            : fromFolder with { TmdbId = tmdbId };
    }

    // ---------------------------------------------------------------- TV

    private async Task ScanTvAsync(LibraryFolder folder, Counts counts, CancellationToken ct)
    {
        var failedDirs = new List<string>();
        var showDirs = SafeSubdirectories(new DirectoryInfo(folder.Path), failedDirs);
        var shows = showDirs.Select(d => (Dir: d, Files: FindVideos(d, failedDirs, ct))).ToList();
        var total = shows.Sum(s => s.Files.Count);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var seriesByPath = await db.Series
            .Where(s => s.LibraryFolderId == folder.Id)
            .Include(s => s.Seasons)
            .ToDictionaryAsync(s => s.FolderPath, StringComparer.OrdinalIgnoreCase, ct);
        var episodesByPath = await db.Episodes
            .Where(e => e.Season.Series.LibraryFolderId == folder.Id)
            .ToDictionaryAsync(e => e.FilePath, StringComparer.OrdinalIgnoreCase, ct);
        var seenSeries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenEpisodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var now = DateTime.UtcNow;
        var done = 0;

        foreach (var (showDir, files) in shows)
        {
            ct.ThrowIfCancellationRequested();
            seenSeries.Add(showDir.FullName);

            if (!seriesByPath.TryGetValue(showDir.FullName, out var series))
            {
                if (files.Count == 0) continue;   // a folder with no videos is not a show (yet)

                var info = MediaNameParser.ParseMovie(showDir.Name);
                series = new Series
                {
                    LibraryFolderId = folder.Id,
                    FolderPath = showDir.FullName,
                    Title = info.Title,
                    SortTitle = TitleHelper.MakeSortTitle(info.Title),
                    Year = info.Year,
                    TmdbId = info.TmdbId,
                    DateAddedUtc = now,
                    MetadataStatus = MetadataStatus.Pending,
                };
                db.Series.Add(series);
                await db.SaveChangesAsync(ct);   // episodes need series.Id (Episode.SeriesId has no navigation)
                seriesByPath[series.FolderPath] = series;
            }
            else if (series.IsMissing)
            {
                series.IsMissing = false;
            }

            var seasons = series.Seasons.ToDictionary(s => s.SeasonNumber);
            foreach (var file in files)
            {
                seenEpisodes.Add(file.FullName);

                if (episodesByPath.TryGetValue(file.FullName, out var existing))
                {
                    if (Refresh(existing, file)) counts.Updated++;
                }
                else if (MediaNameParser.ParseEpisode(file.Name) is not { } ep)
                {
                    counts.Unparsed++;
                    log.LogInformation("No episode number (SxxEyy) in {File}, skipped", file.FullName);
                }
                else
                {
                    // "Season 01" folder wins; files directly in the show folder use the SxxEyy season
                    var inShowRoot = string.Equals(file.DirectoryName, showDir.FullName, StringComparison.OrdinalIgnoreCase);
                    var seasonNumber = (inShowRoot ? null : MediaNameParser.ParseSeasonFolder(file.Directory!.Name)) ?? ep.Season;

                    if (!seasons.TryGetValue(seasonNumber, out var season))
                    {
                        season = new Season { Series = series, SeasonNumber = seasonNumber };
                        series.Seasons.Add(season);
                        seasons[seasonNumber] = season;
                    }

                    season.Episodes.Add(new Episode
                    {
                        SeriesId = series.Id,
                        SeasonNumber = seasonNumber,
                        EpisodeNumber = ep.Episode,
                        EpisodeNumberEnd = ep.EpisodeEnd,
                        FilePath = file.FullName,
                        FileSize = file.Length,
                        FileModifiedUtc = file.LastWriteTimeUtc,
                        DateAddedUtc = now,
                    });
                    counts.EpisodesAdded++;
                }

                if (++done % ProgressEvery == 0) Report("Scanning TV Shows", done, total, file.Name);
            }
        }
        Report("Scanning TV Shows", total, total, null);

        if (Directory.Exists(folder.Path))
        {
            foreach (var episode in episodesByPath.Values)
            {
                if (episode.IsMissing || seenEpisodes.Contains(episode.FilePath) || IsUnderAny(episode.FilePath, failedDirs)) continue;
                episode.IsMissing = true;
                counts.Missing++;
            }
            foreach (var series in seriesByPath.Values)
            {
                if (!series.IsMissing && !seenSeries.Contains(series.FolderPath) && !IsUnderAny(series.FolderPath, failedDirs))
                    series.IsMissing = true;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- Helpers

    /// <summary>Clears IsMissing and picks up size or date changes. True if anything changed.</summary>
    private static bool Refresh(Movie movie, FileInfo file)
    {
        var changed = movie.IsMissing || movie.FileSize != file.Length || movie.FileModifiedUtc != file.LastWriteTimeUtc;
        movie.IsMissing = false;
        movie.FileSize = file.Length;
        movie.FileModifiedUtc = file.LastWriteTimeUtc;
        return changed;
    }

    private static bool Refresh(Episode episode, FileInfo file)
    {
        var changed = episode.IsMissing || episode.FileSize != file.Length || episode.FileModifiedUtc != file.LastWriteTimeUtc;
        episode.IsMissing = false;
        episode.FileSize = file.Length;
        episode.FileModifiedUtc = file.LastWriteTimeUtc;
        return changed;
    }

    /// <summary>
    /// Every video under <paramref name="root"/>, skipping ignored folders. Folders that cannot be read are
    /// logged and added to <paramref name="failedDirs"/>, so their files are not mistaken for missing ones.
    /// </summary>
    private List<FileInfo> FindVideos(DirectoryInfo root, List<string> failedDirs, CancellationToken ct)
    {
        var result = new List<FileInfo>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            try
            {
                result.AddRange(dir.EnumerateFiles().Where(FileFilters.IsVideo));
                foreach (var sub in dir.EnumerateDirectories())
                    if (!FileFilters.IsIgnoredFolder(sub)) pending.Push(sub);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                failedDirs.Add(dir.FullName);
                log.LogWarning(ex, "Could not read folder {Path}", dir.FullName);
            }
        }
        return result;
    }

    private List<DirectoryInfo> SafeSubdirectories(DirectoryInfo dir, List<string> failedDirs)
    {
        try
        {
            return dir.EnumerateDirectories().Where(d => !FileFilters.IsIgnoredFolder(d)).ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            failedDirs.Add(dir.FullName);
            log.LogWarning(ex, "Could not read folder {Path}", dir.FullName);
            return [];
        }
    }

    private static bool IsUnderAny(string path, List<string> dirs) =>
        dirs.Any(d => string.Equals(path, d, StringComparison.OrdinalIgnoreCase) || LibraryFolderService.IsInside(path, d));

    private void Report(string stage, int done, int total, string? item) =>
        ProgressChanged?.Invoke(this, new ScanProgress(stage, done, total, item));

    private sealed class Counts
    {
        public int MoviesAdded, EpisodesAdded, Updated, Missing, Unparsed, Unavailable, Failed;

        public ScanSummary ToSummary(TimeSpan duration) =>
            new(MoviesAdded, EpisodesAdded, Updated, Missing, Unparsed, Unavailable, Failed, duration);
    }
}
