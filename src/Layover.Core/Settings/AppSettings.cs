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

    /// <summary>Make seek bar previews in the background (only while plugged in and nothing is playing).</summary>
    public bool SeekPreviews { get; set; } = true;

    // General
    public bool ScanOnStartup { get; set; } = true;

    /// <summary>Scan by itself when files are added to, removed from or renamed in a connected library.</summary>
    public bool WatchLibraryFolders { get; set; } = true;

    // Main window, in WPF units. Left and Top stay null until the window has been closed once.
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 860;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Browse and control playback with an Xbox style controller.</summary>
    public bool GamepadEnabled { get; set; } = true;

    /// <summary>Where the mini player was last time; null until it has been used.</summary>
    public double? MiniPlayerLeft { get; set; }
    public double? MiniPlayerTop { get; set; }
    public double MiniPlayerWidth { get; set; } = MiniPlayer.DefaultWidth;
    public double MiniPlayerHeight { get; set; } = MiniPlayer.DefaultHeight;

    // Downloads (Browse). An app counts as set up when its API key is saved. The keys stay in this file on
    // this PC and are never logged or shown again once saved.
    public string RadarrUrl { get; set; } = Downloads.ArrRules.DefaultRadarrUrl;
    public string? RadarrApiKey { get; set; }
    public int? RadarrQualityProfileId { get; set; }
    public string? RadarrRootFolder { get; set; }

    public string SonarrUrl { get; set; } = Downloads.ArrRules.DefaultSonarrUrl;
    public string? SonarrApiKey { get; set; }
    public int? SonarrQualityProfileId { get; set; }
    public string? SonarrRootFolder { get; set; }

    /// <summary>For titles not in English: the audio the language rules prefer.</summary>
    public Downloads.DownloadAudio DownloadAudio { get; set; } = Downloads.DownloadAudio.Original;

    /// <summary>Two letter code of the subtitles the language rules look for; null for "don't mind".</summary>
    public string? DownloadSubtitleLanguage { get; set; } = "en";

    /// <summary>
    /// Recommended rows on Browse. Sends the TMDB ids of watched and recently added titles to TMDB to ask
    /// for similar ones; nothing else leaves the PC.
    /// </summary>
    public bool RecommendationsEnabled { get; set; } = true;
}
