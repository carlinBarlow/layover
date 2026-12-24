namespace Layover.Core;

/// <summary>
/// Locations of everything the app writes. All app data lives under %LOCALAPPDATA%\Layover;
/// the app never writes into media folders.
/// </summary>
public static class AppPaths
{
    /// <summary>Points the app at another data folder, for trying things on a throwaway library.</summary>
    public const string DataDirEnvVar = "LAYOVER_DATA_DIR";

    public static string Root { get; } =
        Environment.GetEnvironmentVariable(DataDirEnvVar) is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Layover");

    public static string Database => Path.Combine(Root, "library.db");
    public static string Images   => Path.Combine(Root, "images");
    public static string Logs     => Path.Combine(Root, "logs");
    public static string Settings => Path.Combine(Root, "settings.json");

    /// <summary>Seek bar preview frames, one folder per title.</summary>
    public static string Trickplay => Path.Combine(Root, "trickplay");

    /// <summary>TMDB's suggestions for each seed title, kept for a day (Browse's recommended rows).</summary>
    public static string Recommendations => Path.Combine(Root, "recommendations.json");

    /// <summary>Downloads that arrived without the wanted audio or subtitles, for the detail pages' warning.</summary>
    public static string DownloadChecks => Path.Combine(Root, "download-checks.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Images);
        Directory.CreateDirectory(Logs);
    }
}
