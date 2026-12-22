using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Messages;
using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core;
using Layover.Core.Models;
using Layover.Core.Parsing;
using Layover.Core.Services;
using Layover.Infrastructure.Settings;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

/// <summary>An entry in a language list. Code null is "File default" or "Off".</summary>
public sealed record LanguageOption(string? Code, string Name)
{
    public override string ToString() => Name;   // what the closed drop down and screen readers show
}

public partial class SettingsViewModel : ObservableObject, INavigationAware
{
    // The languages most films and shows come with; a code typed into settings.json by hand is added on load
    private static readonly string[] CommonLanguages = ["en", "es", "fr", "de", "it", "pt", "ja", "ko", "zh"];

    // TMDB language codes: the language plus the country whose titles and release names to prefer
    private static readonly (string Code, string Name)[] MetadataLanguages =
    [
        ("en-US", "English (US)"), ("en-GB", "English (UK)"), ("es-ES", "Spanish (Spain)"), ("es-MX", "Spanish (Mexico)"),
        ("fr-FR", "French"), ("de-DE", "German"), ("it-IT", "Italian"), ("pt-BR", "Portuguese (Brazil)"),
        ("pt-PT", "Portuguese (Portugal)"), ("ja-JP", "Japanese"), ("ko-KR", "Korean"), ("zh-CN", "Chinese (Simplified)"),
    ];

    private readonly ISettingsService _settings;
    private readonly bool _ready;
    private readonly ILibraryFolderService _folders;
    private readonly ILibraryScanner _scanner;
    private readonly IMetadataService _metadata;
    private readonly IImageCache _images;
    private readonly ShellViewModel _shell;
    private readonly IDialogService _dialogs;
    private readonly ILogger<SettingsViewModel> _log;

    [ObservableProperty]
    private bool _hasFolders;

    public SettingsViewModel(ISettingsService settings, ILibraryFolderService folders, ILibraryScanner scanner,
                             IMetadataService metadata, IImageCache images, ShellViewModel shell,
                             IDialogService dialogs, ILogger<SettingsViewModel> log)
    {
        _settings = settings;
        _folders = folders;
        _scanner = scanner;
        _metadata = metadata;
        _images = images;
        _shell = shell;
        _dialogs = dialogs;
        _log = log;

        var s = settings.Current;
        AudioLanguages = LanguageList("File default", s.PreferredAudioLanguage);
        SubtitleLanguages = LanguageList("Off", s.PreferredSubtitleLanguage);
        AudioLanguage = Find(AudioLanguages, s.PreferredAudioLanguage);
        SubtitleLanguage = Find(SubtitleLanguages, s.PreferredSubtitleLanguage);
        MetadataLanguageOptions = MetadataLanguages.Select(l => new LanguageOption(l.Code, l.Name)).ToList();
        if (!MetadataLanguageOptions.Any(o => o.Code == s.MetadataLanguage))   // set by hand in settings.json
            MetadataLanguageOptions.Add(new LanguageOption(s.MetadataLanguage, s.MetadataLanguage));
        MetadataLanguage = MetadataLanguageOptions.First(o => o.Code == s.MetadataLanguage);
        HardwareDecoding = s.HardwareDecoding;
        AutoPlayNextEpisode = s.AutoPlayNextEpisode;
        ScanOnStartup = s.ScanOnStartup;
        _ready = true;

        UpdateKeyStatus();

        // Refresh counts and "last scanned" after every scan, whoever started it
        WeakReferenceMessenger.Default.Register<SettingsViewModel, LibraryChangedMessage>(
            this, static (vm, msg) => { _ = vm.LoadFoldersAsync(); });
    }

    public ObservableCollection<LibraryFolderRow> Folders { get; } = [];

    public string DataFolder => AppPaths.Root;
    public string LogsFolder => AppPaths.Logs;

    public string Version { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0]   // drop the "+commit" suffix the SDK appends
        ?? "unknown";

    public async Task OnNavigatedToAsync(object? parameter)
    {
        await LoadFoldersAsync();
        await UpdateImageCacheSizeAsync();
    }

    // ------------------------------------------------------------------ TMDB key

    /// <summary>Where the key comes from ("Saved in Settings"), never the key itself.</summary>
    [ObservableProperty]
    private string _tmdbKeyStatus = "";

    [ObservableProperty]
    private bool _hasTmdbKey;

    /// <summary>A key is stored in settings.json (so the box can remove it), not only in .env.</summary>
    [ObservableProperty]
    private bool _hasSavedKey;

    /// <summary>The result of the last save or test, shown under the key.</summary>
    [ObservableProperty]
    private string? _connectionMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    [NotifyPropertyChangedFor(nameof(CanSaveKey))]
    private bool _isCheckingConnection;

    public bool CanSaveKey => !IsCheckingConnection;

    private void UpdateKeyStatus()
    {
        HasSavedKey = !string.IsNullOrWhiteSpace(_settings.Current.TmdbApiKey);
        HasTmdbKey = _settings.TmdbApiKey is not null;
        TmdbKeyStatus = HasSavedKey ? "Saved in Settings"
            : HasTmdbKey ? "Loaded from .env (development)"
            : "Not set";
    }

    /// <summary>
    /// Saves a key typed into the box, after checking it with TMDB when possible. A blank box removes the saved
    /// key. Called by the view, since a PasswordBox's text can't be bound.
    /// </summary>
    /// <returns>False when TMDB refused the key, so the box keeps it for correcting.</returns>
    public async Task<bool> SaveApiKeyAsync(string typed)
    {
        typed = typed.Trim();
        if (typed.Length == 0)
        {
            if (!HasSavedKey) return true;
            _settings.Current.TmdbApiKey = null;
            await SaveSettingsAsync();
            UpdateKeyStatus();
            ConnectionMessage = "Key removed.";
            return true;
        }

        IsCheckingConnection = true;
        try
        {
            var result = await _metadata.CheckConnectionAsync(typed);
            if (result == TmdbConnection.KeyRejected)
            {
                ConnectionMessage = "TMDB didn't accept this key, so it wasn't saved. Check you copied the API Key (v3 auth).";
                return false;
            }

            _settings.Current.TmdbApiKey = typed;
            await SaveSettingsAsync();
            UpdateKeyStatus();
            ConnectionMessage = result == TmdbConnection.Connected
                ? "Saved. Connected to TMDB."
                : "Saved. TMDB couldn't be reached to check it; details are fetched next time you're online.";

            // Fetch details for anything still waiting; a scan does that once it has finished
            if (result == TmdbConnection.Connected) _ = ScanNowAsync();
            return true;
        }
        finally { IsCheckingConnection = false; }
    }

    private bool CanTestConnection() => !IsCheckingConnection;

    [RelayCommand(CanExecute = nameof(CanTestConnection))]
    private async Task TestConnection()
    {
        IsCheckingConnection = true;
        ConnectionMessage = "Checking…";
        try { ConnectionMessage = ShellViewModel.ConnectionMessage(await _metadata.CheckConnectionAsync()); }
        finally { IsCheckingConnection = false; }
    }

    public List<LanguageOption> MetadataLanguageOptions { get; }

    [ObservableProperty]
    private LanguageOption? _metadataLanguage;

    partial void OnMetadataLanguageChanged(LanguageOption? value)
    {
        if (!_ready || value?.Code is null) return;
        _settings.Current.MetadataLanguage = value.Code;
        _ = SaveSettingsAsync();
    }

    // ------------------------------------------------------------------ general

    [ObservableProperty]
    private bool _hardwareDecoding;

    partial void OnHardwareDecodingChanged(bool value)
    {
        if (!_ready) return;
        _settings.Current.HardwareDecoding = value;
        _ = SaveSettingsAsync();
    }

    [ObservableProperty]
    private bool _autoPlayNextEpisode;

    partial void OnAutoPlayNextEpisodeChanged(bool value)
    {
        if (!_ready) return;
        _settings.Current.AutoPlayNextEpisode = value;
        _ = SaveSettingsAsync();
    }

    [ObservableProperty]
    private bool _scanOnStartup;

    partial void OnScanOnStartupChanged(bool value)
    {
        if (!_ready) return;
        _settings.Current.ScanOnStartup = value;
        _ = SaveSettingsAsync();
    }

    // ------------------------------------------------------------------ maintenance

    /// <summary>"42 MB of artwork".</summary>
    [ObservableProperty]
    private string _imageCacheSize = "";

    private async Task UpdateImageCacheSizeAsync()
    {
        var bytes = await Task.Run(_images.SizeInBytes);
        ImageCacheSize = $"{DisplayText.FileSize(bytes)} of downloaded artwork";
    }

    [RelayCommand]
    private async Task RefreshAllMetadata()
    {
        if (!_dialogs.Confirm("Refresh all details",
                "Fetch titles, descriptions and episode details again for every movie and show?\n\n" +
                "Useful after changing the metadata language. Needs an internet connection, and a big library takes a few minutes. " +
                "Matches you fixed by hand are kept.")) return;
        if (await _shell.RefreshAllMetadataAsync(clearImagesFirst: false) is { } problem)
            _dialogs.ShowError("Can't refresh details", problem);
    }

    [RelayCommand]
    private async Task ClearImageCache()
    {
        if (!_dialogs.Confirm("Clear image cache",
                $"Delete {ImageCacheSize} and download it again now?\n\n" +
                "This needs an internet connection: until the download finishes, posters show placeholders. " +
                "Artwork saved in your media folders isn't touched.")) return;
        if (await _shell.RefreshAllMetadataAsync(clearImagesFirst: true) is { } problem)
            _dialogs.ShowError("Can't clear the image cache", problem);
        await UpdateImageCacheSizeAsync();
    }

    [RelayCommand]
    private void OpenLogsFolder() => OpenInExplorer(AppPaths.Logs);

    // ------------------------------------------------------------------ playback languages

    public IReadOnlyList<LanguageOption> AudioLanguages { get; }
    public IReadOnlyList<LanguageOption> SubtitleLanguages { get; }

    [ObservableProperty]
    private LanguageOption? _audioLanguage;

    [ObservableProperty]
    private LanguageOption? _subtitleLanguage;

    partial void OnAudioLanguageChanged(LanguageOption? value)
    {
        if (!_ready || value is null) return;
        _settings.Current.PreferredAudioLanguage = value.Code;
        _ = SaveSettingsAsync();
    }

    partial void OnSubtitleLanguageChanged(LanguageOption? value)
    {
        if (!_ready || value is null) return;
        _settings.Current.PreferredSubtitleLanguage = value.Code;
        _ = SaveSettingsAsync();
    }

    private async Task SaveSettingsAsync()
    {
        try { await _settings.SaveAsync(); }
        catch (Exception ex)
        {
            _log.LogError(ex, "Saving settings failed");
            _dialogs.ShowError("Couldn't save settings", "Your change applies until Layover closes. Details are in the log.");
        }
    }

    private static List<LanguageOption> LanguageList(string noneLabel, string? current)
    {
        var codes = CommonLanguages.ToList();
        if (LanguageCodes.Normalize(current) is { } code && !codes.Contains(code)) codes.Add(code);
        return codes.Select(c => new LanguageOption(c, MediaFormat.LanguageName(c) ?? c))
                    .OrderBy(o => o.Name, StringComparer.CurrentCulture)
                    .Prepend(new LanguageOption(null, noneLabel))
                    .ToList();
    }

    // Settings may hold "eng" or "English" (older files, or edited by hand): compare normalized codes
    private static LanguageOption Find(IReadOnlyList<LanguageOption> options, string? code) =>
        options.FirstOrDefault(o => o.Code == LanguageCodes.Normalize(code)) ?? options[0];

    private async Task LoadFoldersAsync()
    {
        var all = await _folders.GetAllAsync();
        Folders.Clear();
        foreach (var info in all) Folders.Add(new LibraryFolderRow(info));
        HasFolders = Folders.Count > 0;
    }

    [RelayCommand]
    private Task AddMoviesFolder() => AddFolderAsync(LibraryKind.Movies, "Choose your Movies folder");

    [RelayCommand]
    private Task AddTvFolder() => AddFolderAsync(LibraryKind.TvShows, "Choose your TV Shows folder");

    private async Task AddFolderAsync(LibraryKind kind, string title)
    {
        if (_dialogs.PickFolder(title) is not { } path) return;
        try
        {
            await _folders.AddAsync(path, kind);
        }
        catch (LibraryFolderException ex)
        {
            _dialogs.ShowError("Can't add this folder", ex.Message);
            return;
        }
        await LoadFoldersAsync();
        await ScanNowAsync();   // show its contents straight away
    }

    [RelayCommand]
    private async Task RemoveFolder(LibraryFolderRow row)
    {
        var confirmed = _dialogs.Confirm("Remove library folder",
            $"Remove {row.Path} from Layover?\n\n" +
            "Your files are not touched. Layover forgets the items in this folder, including their watch progress.");
        if (!confirmed) return;

        await _folders.RemoveAsync(row.Id);
        await LoadFoldersAsync();
    }

    [RelayCommand]
    private async Task ScanNowAsync()
    {
        try
        {
            await _scanner.ScanAsync();   // the shell's status pill shows progress; counts refresh via the message
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Library scan failed");
            _dialogs.ShowError("Scan failed", "The library scan didn't finish. Details are in the log.");
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenInExplorer(AppPaths.Root);

    private static void OpenInExplorer(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
}
