using System.Globalization;

namespace Layover.Core.Downloads;

/// <summary>Small decisions about Radarr and Sonarr that don't need the network, kept here so they can be tested.</summary>
public static class ArrRules
{
    public const string DefaultRadarrUrl = "http://localhost:7878";
    public const string DefaultSonarrUrl = "http://localhost:8989";

    public static string DefaultUrl(ArrApp app) => app == ArrApp.Radarr ? DefaultRadarrUrl : DefaultSonarrUrl;

    public static string Name(ArrApp app) => app == ArrApp.Radarr ? "Radarr" : "Sonarr";

    /// <summary>
    /// Tidies a typed address: adds http:// when no scheme is given, and drops a trailing slash or a pasted
    /// "/api/v3" part. Null when it isn't a usable http(s) address.
    /// </summary>
    public static string? NormalizeUrl(string? typed)
    {
        var text = typed?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0)
            return null;

        var path = uri.AbsolutePath.TrimEnd('/');
        foreach (var tail in new[] { "/api/v3", "/api" })
            if (path.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) { path = path[..^tail.Length]; break; }

        return $"{uri.Scheme}://{uri.Authority}{path}";
    }

    /// <summary>The seasons to monitor. Season 0 (specials) is only included when picked by hand.</summary>
    public static IReadOnlySet<int> SeasonsToMonitor(IEnumerable<int> seasonNumbers, SeasonChoice choice, IEnumerable<int>? picked = null)
    {
        var all = seasonNumbers.Distinct().Order().ToList();
        var regular = all.Where(n => n > 0).ToList();
        return choice switch
        {
            SeasonChoice.All => regular.ToHashSet(),
            SeasonChoice.First => regular.Take(1).ToHashSet(),
            SeasonChoice.Latest => regular.TakeLast(1).ToHashSet(),
            _ => (picked ?? []).Where(all.Contains).ToHashSet(),
        };
    }

    /// <summary>
    /// The profile to use: the saved one if it still exists, else one aimed at 1080p, else the first.
    /// </summary>
    public static ArrProfile? PickProfile(IReadOnlyList<ArrProfile> profiles, int? savedId)
    {
        if (savedId is { } id && profiles.FirstOrDefault(p => p.Id == id) is { } saved) return saved;
        return profiles.FirstOrDefault(p => p.Name.Contains("1080", StringComparison.OrdinalIgnoreCase))
               ?? profiles.FirstOrDefault();
    }

    /// <summary>
    /// The root folder to use: the saved one if it still exists, else one inside a Layover library of the
    /// right kind, else the first.
    /// </summary>
    public static ArrRootFolder? PickRootFolder(IReadOnlyList<ArrRootFolder> folders, string? saved, IEnumerable<string> libraryPaths)
    {
        if (saved is not null && folders.FirstOrDefault(f => SamePath(f.Path, saved)) is { } match) return match;
        var libraries = libraryPaths.ToList();
        return folders.FirstOrDefault(f => IsInsideAny(f.Path, libraries)) ?? folders.FirstOrDefault();
    }

    /// <summary>True when <paramref name="path"/> is one of <paramref name="libraryPaths"/> or inside one.</summary>
    public static bool IsInsideAny(string path, IEnumerable<string> libraryPaths)
    {
        var p = Trim(path);
        foreach (var library in libraryPaths)
        {
            var l = Trim(library);
            if (p.Equals(l, StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith(l + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>
    /// The root folder that directly holds a show folder ("F:\TV" for "F:\TV\Breaking Bad"), so Sonarr can be
    /// pointed at that folder as it is. Null when none of them does.
    /// </summary>
    public static ArrRootFolder? RootFolderHolding(string showFolder, IReadOnlyList<ArrRootFolder> roots)
    {
        var parent = Path.GetDirectoryName(Trim(showFolder));
        return parent is null ? null : roots.FirstOrDefault(r => SamePath(r.Path, parent));
    }

    /// <summary>The folder a show folder sits in, for "Add F:\TV as a root folder in Sonarr".</summary>
    public static string? ParentFolder(string showFolder) => Path.GetDirectoryName(Trim(showFolder));

    /// <summary>True when a Radarr or Sonarr folder format writes the TMDB id ("{tmdb-{TmdbId}}").</summary>
    public static bool FolderFormatHasTmdbId(string? format) =>
        format is not null && format.Contains("{TmdbId}", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder format to paste into Radarr or Sonarr so Layover matches titles exactly.</summary>
    public static string SuggestedFolderFormat(ArrApp app) => app == ArrApp.Radarr
        ? "{Movie CleanTitle} ({Release Year}) {tmdb-{TmdbId}}"
        : "{Series TitleYear} {tmdb-{TmdbId}}";

    /// <summary>"S01E02".</summary>
    public static string EpisodeCode(int season, int episode) =>
        string.Create(CultureInfo.InvariantCulture, $"S{season:00}E{episode:00}");

    /// <summary>Button and badge wording for a status: "Requested", "Downloading 42%".</summary>
    public static string Describe(DownloadStatus status) => status.State switch
    {
        RequestState.Requested => "Requested",
        RequestState.Downloading => string.Create(CultureInfo.InvariantCulture, $"Downloading {Percent(status.Progress)}%"),
        RequestState.Downloaded => "Downloaded",
        _ => "Download",
    };

    /// <summary>Whole percent, never showing 100 until it is really done.</summary>
    public static int Percent(double progress) =>
        progress >= 1 ? 100 : Math.Clamp((int)Math.Floor(progress * 100), 0, 99);

    /// <summary>"12 min left", "1 h 5 min left"; null when unknown.</summary>
    public static string? TimeLeftText(TimeSpan? left)
    {
        if (left is not { } t || t <= TimeSpan.Zero) return null;
        if (t.TotalMinutes < 1) return "Less than a minute left";
        var hours = (int)t.TotalHours;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours} h {t.Minutes} min left")
            : string.Create(CultureInfo.InvariantCulture, $"{t.Minutes} min left");
    }

    private static bool SamePath(string a, string b) => Trim(a).Equals(Trim(b), StringComparison.OrdinalIgnoreCase);

    private static string Trim(string path) =>
        path.Replace('/', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar);
}
