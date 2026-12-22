namespace Layover.Infrastructure.Metadata;

/// <summary>
/// Finds artwork the user already keeps next to their media (Kodi, Plex and Jellyfin conventions). Read only:
/// Layover never writes into media folders. Local artwork wins over TMDB's.
/// </summary>
public static class LocalArtwork
{
    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png"];
    private static readonly string[] PosterNames = ["poster", "folder", "cover"];
    private static readonly string[] BackdropNames = ["fanart", "backdrop", "background"];

    /// <summary>
    /// "Movie (2010)-poster.jpg" next to the file, or poster.jpg / folder.jpg / cover.jpg in the movie's folder.
    /// The folder names are ignored for a loose file in the library root, where they would belong to every movie.
    /// </summary>
    public static string? FindMoviePoster(string movieFile, string libraryRoot) =>
        FindForMovie(movieFile, libraryRoot, "-poster", PosterNames);

    public static string? FindMovieBackdrop(string movieFile, string libraryRoot) =>
        FindForMovie(movieFile, libraryRoot, "-fanart", BackdropNames);

    public static string? FindSeriesPoster(string seriesFolder) => FindIn(seriesFolder, PosterNames);
    public static string? FindSeriesBackdrop(string seriesFolder) => FindIn(seriesFolder, BackdropNames);

    private static string? FindForMovie(string movieFile, string libraryRoot, string suffix, string[] folderNames)
    {
        var dir = Path.GetDirectoryName(movieFile);
        if (dir is null) return null;

        var sameName = FindIn(dir, [Path.GetFileNameWithoutExtension(movieFile) + suffix]);
        if (sameName is not null) return sameName;

        var isLibraryRoot = string.Equals(Path.TrimEndingDirectorySeparator(dir),
                                          Path.TrimEndingDirectorySeparator(libraryRoot), StringComparison.OrdinalIgnoreCase);
        return isLibraryRoot ? null : FindIn(dir, folderNames);
    }

    private static string? FindIn(string dir, string[] names)
    {
        foreach (var name in names)
            foreach (var ext in Extensions)
            {
                var path = Path.Combine(dir, name + ext);
                if (File.Exists(path)) return path;
            }
        return null;
    }
}
