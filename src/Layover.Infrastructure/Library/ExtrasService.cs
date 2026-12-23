using Layover.Core;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Layover.Infrastructure.Data;
using Layover.Infrastructure.Scanning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Library;

/// <summary>
/// Looks for extras next to a title when its page opens. A movie in its own folder gets that folder's extras
/// folders and suffixed files; a movie sharing a folder (or loose in the library) only gets files named after
/// it ("Heat (1995)-trailer.mkv"). A show gets the extras folders in its own folder and in each season folder.
/// </summary>
public sealed class ExtrasService(IDbContextFactory<LayoverDbContext> dbFactory, ILogger<ExtrasService> log) : IExtrasService
{
    public async Task<IReadOnlyList<ExtraInfo>> GetExtrasAsync(LibraryItemKind kind, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        try
        {
            if (kind == LibraryItemKind.Movie)
            {
                var movie = await db.Movies.AsNoTracking().Where(m => m.Id == id)
                    .Select(m => new { m.FilePath, Root = m.LibraryFolder.Path }).FirstOrDefaultAsync(ct);
                return movie is null ? [] : await Task.Run(() => ForMovie(movie.FilePath, movie.Root), ct);
            }
            if (kind == LibraryItemKind.Series)
            {
                var folder = await db.Series.AsNoTracking().Where(s => s.Id == id).Select(s => s.FolderPath).FirstOrDefaultAsync(ct);
                return folder is null ? [] : await Task.Run(() => ForShow(folder), ct);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogInformation(ex, "Couldn't look for extras for {Kind} {Id}", kind, id);
        }
        return [];
    }

    public static IReadOnlyList<ExtraInfo> ForMovie(string moviePath, string libraryRoot)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(moviePath)!);
        if (!dir.Exists) return [];
        var stem = Path.GetFileNameWithoutExtension(moviePath);
        var loose = string.Equals(Path.TrimEndingDirectorySeparator(dir.FullName), Path.TrimEndingDirectorySeparator(libraryRoot),
                                  StringComparison.OrdinalIgnoreCase);
        var shared = loose || dir.EnumerateFiles().Count(FileFilters.IsVideo) > 1;

        var found = new List<ExtraInfo>();
        foreach (var file in dir.EnumerateFiles().Where(FileFilters.IsVideoFile))
        {
            if (Extras.FromSuffix(Path.GetFileNameWithoutExtension(file.Name)) is not { } tagged) continue;
            // In a shared folder an extra must be named after this movie
            if (shared && !string.Equals(tagged.Stem.Trim(), stem, StringComparison.OrdinalIgnoreCase)) continue;
            found.Add(new ExtraInfo(file.FullName, Title(file, tagged.Category), tagged.Category));
        }
        if (!shared) found.AddRange(FromFolders(dir, context: null));
        return Extras.Sort(found);
    }

    public static IReadOnlyList<ExtraInfo> ForShow(string showFolder)
    {
        var dir = new DirectoryInfo(showFolder);
        if (!dir.Exists) return [];
        var found = FromFolders(dir, context: null).ToList();
        foreach (var season in dir.EnumerateDirectories())
        {
            if (MediaNameParser.ParseSeasonFolder(season.Name) is { } number)
                found.AddRange(FromFolders(season, DisplayText.SeasonName(number)));
        }
        return Extras.Sort(found);
    }

    /// <summary>Videos inside the extras folders ("Featurettes", "Trailers") directly under <paramref name="dir"/>.</summary>
    private static IEnumerable<ExtraInfo> FromFolders(DirectoryInfo dir, string? context)
    {
        foreach (var sub in dir.EnumerateDirectories())
        {
            if (Extras.CategoryForFolder(sub.Name) is not { } category) continue;
            foreach (var file in sub.EnumerateFiles("*", SearchOption.AllDirectories).Where(FileFilters.IsVideoFile))
            {
                // "Extras\Inception-trailer.mkv" says more than the folder does
                var tagged = Extras.FromSuffix(Path.GetFileNameWithoutExtension(file.Name));
                var kind = category == ExtraCategory.Extra && tagged is { } t ? t.Category : category;
                yield return new ExtraInfo(file.FullName, Title(file, kind), kind, context);
            }
        }
    }

    // "Inception-trailer.mkv" is just "Trailer"; "Making of-featurette.mkv" is "Making of"
    private static string Title(FileInfo file, ExtraCategory category)
    {
        var name = Path.GetFileNameWithoutExtension(file.Name);
        var title = Extras.CleanTitle(name);
        return Extras.FromSuffix(name) is { } tagged && MediaNameParser.ParseMovie(tagged.Stem).Year is not null
            ? Extras.CategoryName(category)
            : title;
    }
}
