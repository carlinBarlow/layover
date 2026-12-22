namespace Layover.Core.Settings;

/// <summary>User settings, saved as JSON in %LOCALAPPDATA%\Layover\settings.json.</summary>
public class AppSettings
{
    /// <summary>
    /// Key entered in the Settings screen. When empty, the TMDB_API_KEY environment variable
    /// (loaded from .env in development) is used instead; see <see cref="Services.ISettingsService.TmdbApiKey"/>.
    /// </summary>
    public string? TmdbApiKey { get; set; }
    public string MetadataLanguage { get; set; } = "en-US";

    // Playback
    // Two letter codes; see TrackChooser for how they are applied
    public string? PreferredAudioLanguage { get; set; } = "en";   // null = the file's default track
    public string? PreferredSubtitleLanguage { get; set; }        // null = off, except forced subtitles
    public bool HardwareDecoding { get; set; } = true;
    public double Volume { get; set; } = 80;

    /// <summary>At the end of an episode, count down from 10 and play the next one.</summary>
    public bool AutoPlayNextEpisode { get; set; } = true;

    // General
    public bool ScanOnStartup { get; set; } = true;

    // Main window, in WPF units. Left and Top stay null until the window has been closed once.
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 860;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
}
