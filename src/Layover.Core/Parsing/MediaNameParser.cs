using System.Text.RegularExpressions;

namespace Layover.Core.Parsing;

/// <summary>Reads titles, years and episode numbers out of folder and file names.</summary>
public static partial class MediaNameParser
{
    // "Inception (2010)", "The Matrix (1999)" (tmdbid tag already removed)
    [GeneratedRegex(@"^(?<title>.+?)\s*\((?<year>(?:19|20)\d{2})\)", RegexOptions.IgnoreCase)]
    private static partial Regex CleanMovieRegex();

    // "[tmdbid-27205]" (Jellyfin), "{tmdb-27205}" and "[tmdb-27205]" (Radarr and Sonarr folder formats)
    [GeneratedRegex(@"[\[\{]tmdb(?:id)?-(?<id>\d+)[\]\}]", RegexOptions.IgnoreCase)]
    private static partial Regex TmdbIdRegex();

    // Other ids Radarr and Sonarr can put in folder names ("{tvdb-81189}", "[imdbid-tt1375666]"); not used, just removed
    [GeneratedRegex(@"\s*[\[\{](?:tvdb|imdb)(?:id)?-[^\]\}]+[\]\}]", RegexOptions.IgnoreCase)]
    private static partial Regex OtherIdRegex();

    // A year between separators: ".2012." " 2012" "[2012]". Never at the very start, so "1917" stays a title.
    [GeneratedRegex(@"(?<=[\s._\-\(\[])(?<year>(?:19|20)\d{2})(?=$|[\s._\-\)\]])")]
    private static partial Regex YearTokenRegex();

    // Junk that marks the end of the title in scene style names
    [GeneratedRegex(@"[\s._\-\[\(](2160p|1080p|720p|480p|4k|uhd|bluray|blu-ray|brrip|bdrip|web-?dl|webrip|hdtv|dvdrip|x264|x265|h\.?264|h\.?265|hevc|remux|proper|repack)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QualityTagRegex();

    // S01E02, s1e2, S01.E02, S01E01-E02, S01E01E02
    [GeneratedRegex(@"[Ss](?<season>\d{1,2})[\s._-]*[Ee](?<episode>\d{1,3})(?:[\s._-]*-?[Ee](?<end>\d{1,3}))?")]
    private static partial Regex SxxEyyRegex();

    // 1x02 (digits must not touch other digits, so "1920x1080" does not match)
    [GeneratedRegex(@"(?<!\d)(?<season>\d{1,2})x(?<episode>\d{2,3})(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex NxNNRegex();

    // "Season 01", "Season 1", "Season.01", "S01"
    [GeneratedRegex(@"^(?:season[\s._-]*|s)(?<n>\d{1,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonFolderRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    /// <summary>
    /// Parses a movie folder name ("Inception (2010)") or, for loose files, a file name without its
    /// extension ("Heat.1995.1080p.BluRay.x264"). Also used for TV show folder names.
    /// </summary>
    public static MovieNameInfo ParseMovie(string name)
    {
        int? tmdbId = null;
        var idMatch = TmdbIdRegex().Match(name);
        if (idMatch.Success)
        {
            tmdbId = int.Parse(idMatch.Groups["id"].Value);
            name = name.Remove(idMatch.Index, idMatch.Length);
        }
        name = WhitespaceRegex().Replace(OtherIdRegex().Replace(name, ""), " ").Trim();

        // Convention names keep their punctuation ("Mr. Robot", "S.W.A.T.")
        var clean = CleanMovieRegex().Match(name);
        if (clean.Success)
            return new(Tidy(clean.Groups["title"].Value), int.Parse(clean.Groups["year"].Value), tmdbId);

        // Messy name: cut at the first quality tag, then use the LAST year token,
        // so "Blade.Runner.2049.2017.1080p" gives "Blade Runner 2049" and 2017
        var quality = QualityTagRegex().Match(name);
        var head = quality.Success ? name[..quality.Index] : name;

        var years = YearTokenRegex().Matches(head);
        if (years.Count > 0)
        {
            var last = years[^1];
            var title = CleanTitle(head[..last.Index]);
            if (title.Length > 0)
                return new(title, int.Parse(last.Groups["year"].Value), tmdbId);
        }
        return new(CleanTitle(head), null, tmdbId);
    }

    /// <summary>Reads "S01E05" (or "1x05") from an episode file name. Null when there is no episode number.</summary>
    public static EpisodeNameInfo? ParseEpisode(string fileName)
    {
        var m = SxxEyyRegex().Match(fileName);
        if (!m.Success) m = NxNNRegex().Match(fileName);
        if (!m.Success) return null;

        int? end = m.Groups["end"].Success ? int.Parse(m.Groups["end"].Value) : null;
        return new(int.Parse(m.Groups["season"].Value), int.Parse(m.Groups["episode"].Value), end);
    }

    /// <summary>"Season 01" gives 1, "Specials" gives 0, anything else gives null.</summary>
    public static int? ParseSeasonFolder(string folderName)
    {
        folderName = folderName.Trim();
        if (folderName.Equals("Specials", StringComparison.OrdinalIgnoreCase)) return 0;
        var m = SeasonFolderRegex().Match(folderName);
        return m.Success ? int.Parse(m.Groups["n"].Value) : null;
    }

    /// <summary>
    /// Tidies a title taken from a messy name. Scene style names with no spaces use dots as
    /// separators ("Tears.of.Steel"), so those dots become spaces; otherwise dots are kept.
    /// </summary>
    public static string CleanTitle(string raw)
    {
        var s = raw.Contains(' ') ? raw : raw.Replace('.', ' ');
        // Leftover brackets around a cut off year, e.g. "Movie [" from "Movie [2010]"
        return Tidy(s).Trim('(', '[', ')', ']', ' ');
    }

    // Underscores to spaces, collapse runs of whitespace, trim. Keeps brackets so
    // "Movie (Director's Cut)" survives intact.
    private static string Tidy(string s)
    {
        s = WhitespaceRegex().Replace(s.Replace('_', ' '), " ");
        return s.Trim(' ', '-');
    }
}
