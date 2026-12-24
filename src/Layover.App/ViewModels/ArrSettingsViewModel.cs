using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.App.Services;
using Layover.Core.Downloads;
using Layover.Core.Models;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>
/// The Radarr or Sonarr part of Settings: address, API key, quality profile and root folder. The key is never
/// read back into the page; the box starts empty and only shows whether a key is saved.
/// </summary>
public partial class ArrSettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IDownloadService _downloads;
    private readonly ILogger _log;
    private readonly Action _changed;
    private IReadOnlyList<string> _libraryPaths = [];
    private bool _loading;

    private readonly IDialogService _dialogs;

    public ArrSettingsViewModel(ArrApp app, ISettingsService settings, IDownloadService downloads, IDialogService dialogs,
                                ILogger log, Action changed)
    {
        App = app;
        _settings = settings;
        _downloads = downloads;
        _dialogs = dialogs;
        _log = log;
        _changed = changed;
        _url = app == ArrApp.Radarr ? settings.Current.RadarrUrl : settings.Current.SonarrUrl;
        UpdateKeyStatus();
    }

    public ArrApp App { get; }
    public string Name => ArrRules.Name(App);
    public string What => App == ArrApp.Radarr ? "movies" : "shows";
    public string Description => App == ArrApp.Radarr
        ? "Radarr finds and downloads movies you pick on Browse, then files them into your Movies library."
        : "Sonarr finds and downloads shows you pick on Browse, then files them into your TV Shows library.";
    public string KeyHelp => $"Find the API key in {Name} under Settings, General, Security.";

    [ObservableProperty]
    private string _url;

    [ObservableProperty]
    private bool _hasKey;

    [ObservableProperty]
    private string _keyStatus = "";

    /// <summary>The last check worked, so profiles and folders are loaded.</summary>
    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    private string? _message;

    [ObservableProperty]
    private IReadOnlyList<ArrProfile> _profiles = [];

    [ObservableProperty]
    private ArrProfile? _selectedProfile;

    [ObservableProperty]
    private IReadOnlyList<ArrRootFolder> _rootFolders = [];

    [ObservableProperty]
    private ArrRootFolder? _selectedRootFolder;

    /// <summary>The chosen root folder isn't a Layover library, so downloads wouldn't show up.</summary>
    [ObservableProperty]
    private string? _rootFolderWarning;

    /// <summary>The folder format doesn't write the TMDB id; matching still works by name.</summary>
    [ObservableProperty]
    private string? _namingTip;

    private void UpdateKeyStatus()
    {
        HasKey = _downloads.IsConfigured(App);
        KeyStatus = HasKey ? "Key saved" : "Not set up";
    }

    /// <summary>Checks the saved setup when Settings opens. Quiet: no message unless something is wrong.</summary>
    public async Task LoadAsync(IReadOnlyList<LibraryFolderInfo> libraries)
    {
        var kind = App == ArrApp.Radarr ? LibraryKind.Movies : LibraryKind.TvShows;
        _libraryPaths = libraries.Where(l => l.Kind == kind).Select(l => l.Path).ToList();
        if (!HasKey) return;

        IsBusy = true;
        try
        {
            var result = await _downloads.TestConnectionAsync(App, Url, null);
            IsConnected = result.Ok;
            Message = result.Ok ? result.Message : result.Message + " Browse will try again when you open it.";
            if (result.Ok) await LoadOptionsAsync();
        }
        finally { IsBusy = false; }
    }

    /// <summary>Saves the address and a typed key after checking them. Called by the view with the PasswordBox text.</summary>
    /// <returns>True when the key was saved, so the box can be emptied.</returns>
    public async Task<bool> SaveAsync(string typedKey)
    {
        var url = ArrRules.NormalizeUrl(Url);
        if (url is null)
        {
            Message = $"That doesn't look like a web address. {Name} usually runs at {ArrRules.DefaultUrl(App)}.";
            return false;
        }
        typedKey = typedKey.Trim();
        if (typedKey.Length == 0 && !HasKey)
        {
            Message = "Paste the API key first. " + KeyHelp;
            return false;
        }

        IsBusy = true;
        Message = "Checking…";
        try
        {
            var result = await _downloads.TestConnectionAsync(App, url, typedKey.Length > 0 ? typedKey : null);
            if (result.KeyRejected)
            {
                Message = $"{Name} didn't accept this key, so it wasn't saved. " + KeyHelp;
                return false;
            }

            Url = url;
            if (App == ArrApp.Radarr)
            {
                _settings.Current.RadarrUrl = url;
                if (typedKey.Length > 0) _settings.Current.RadarrApiKey = typedKey;
            }
            else
            {
                _settings.Current.SonarrUrl = url;
                if (typedKey.Length > 0) _settings.Current.SonarrApiKey = typedKey;
            }
            await _settings.SaveAsync();
            UpdateKeyStatus();
            _changed();

            IsConnected = result.Ok;
            Message = result.Ok ? $"Saved. {result.Message}" : $"Saved, but {char.ToLowerInvariant(result.Message[0])}{result.Message[1..]}";
            if (result.Ok) await LoadOptionsAsync();
            return true;
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task Disconnect()
    {
        if (App == ArrApp.Radarr)
        {
            _settings.Current.RadarrApiKey = null;
            _settings.Current.RadarrQualityProfileId = null;
            _settings.Current.RadarrRootFolder = null;
        }
        else
        {
            _settings.Current.SonarrApiKey = null;
            _settings.Current.SonarrQualityProfileId = null;
            _settings.Current.SonarrRootFolder = null;
        }
        await _settings.SaveAsync();
        UpdateKeyStatus();
        IsConnected = false;
        Profiles = [];
        RootFolders = [];
        RootFolderWarning = NamingTip = null;
        Message = $"Removed. Layover no longer talks to {Name}.";
        _changed();
    }

    /// <summary>
    /// Adds Layover's language formats and the Japanese, Korean and Chinese profiles to Radarr or Sonarr, or updates
    /// them to the current download language settings. Asks first, since it changes the other app's setup.
    /// </summary>
    [RelayCommand]
    private async Task SetUpLanguageRules()
    {
        var basis = SelectedProfile?.Name ?? "your quality profile";
        if (!_dialogs.Confirm("Set up language rules",
                $"Add language rules to {Name}?\n\n" +
                $"Layover adds custom formats named \"{LanguageRules.Prefix}...\" that score releases by their audio and subtitle " +
                $"languages, and three quality profiles (Layover Japanese, Layover Korean and Layover Chinese) copied from {basis}. " +
                $"Browse picks the matching profile for anime, k-drama and Chinese titles.\n\n" +
                "Running this again updates them to your current language choices. Nothing else in " + Name + " is changed.")) return;

        IsBusy = true;
        Message = "Setting up…";
        try
        {
            Message = await _downloads.SetUpLanguageRulesAsync(App);
            await LoadOptionsAsync();
        }
        catch (ArrException ex)
        {
            _log.LogInformation("Setting up language rules in {App} failed: {Reason}", Name, ex.Message);
            Message = ex.Message;
        }
        finally { IsBusy = false; }
    }

    private async Task LoadOptionsAsync()
    {
        try
        {
            var options = await _downloads.GetOptionsAsync(App);
            _loading = true;
            Profiles = options.Profiles;
            RootFolders = options.RootFolders;
            var s = _settings.Current;
            SelectedProfile = ArrRules.PickProfile(options.Profiles, App == ArrApp.Radarr ? s.RadarrQualityProfileId : s.SonarrQualityProfileId);
            SelectedRootFolder = ArrRules.PickRootFolder(options.RootFolders, App == ArrApp.Radarr ? s.RadarrRootFolder : s.SonarrRootFolder, _libraryPaths);
            _loading = false;

            NamingTip = ArrRules.FolderFormatHasTmdbId(options.FolderFormat) || options.FolderFormat is null
                ? null
                : $"Tip: for exact matches, set {Name}'s {(App == ArrApp.Radarr ? "Movie" : "Series")} Folder Format to " +
                  $"{ArrRules.SuggestedFolderFormat(App)} (Settings, Media Management). Without it Layover matches by name.";
            if (options.RootFolders.Count == 0)
                RootFolderWarning = $"{Name} has no root folder yet. Add your {What} library folder in {Name} under Settings, Media Management.";
            await SaveChoicesAsync();   // so the add requests use exactly what is shown
        }
        catch (ArrException ex)
        {
            _log.LogInformation("Couldn't load {App} options: {Reason}", Name, ex.Message);
            Message = ex.Message;
        }
        finally { _loading = false; }
    }

    partial void OnSelectedProfileChanged(ArrProfile? value)
    {
        if (!_loading) _ = SaveChoicesAsync();
    }

    partial void OnSelectedRootFolderChanged(ArrRootFolder? value)
    {
        RootFolderWarning = value is null || ArrRules.IsInsideAny(value.Path, _libraryPaths)
            ? null
            : $"{value.Path} isn't in one of your {What} libraries, so downloads won't show up in Layover. " +
              $"Add it under Libraries above, or pick another folder.";
        if (!_loading) _ = SaveChoicesAsync();
    }

    private async Task SaveChoicesAsync()
    {
        var s = _settings.Current;
        if (App == ArrApp.Radarr)
        {
            s.RadarrQualityProfileId = SelectedProfile?.Id;
            s.RadarrRootFolder = SelectedRootFolder?.Path;
        }
        else
        {
            s.SonarrQualityProfileId = SelectedProfile?.Id;
            s.SonarrRootFolder = SelectedRootFolder?.Path;
        }
        await _settings.SaveAsync();
    }
}
