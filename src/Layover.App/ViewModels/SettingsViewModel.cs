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

    private readonly ISettingsService _settings;
    private readonly bool _ready;
    private readonly ILibraryFolderService _folders;
    private readonly ILibraryScanner _scanner;
    private readonly IDialogService _dialogs;
    private readonly ILogger<SettingsViewModel> _log;

    [ObservableProperty]
    private bool _hasFolders;

    public SettingsViewModel(ISettingsService settings, ILibraryFolderService folders, ILibraryScanner scanner,
                             IDialogService dialogs, ILogger<SettingsViewModel> log)
    {
        _settings = settings;
        _folders = folders;
        _scanner = scanner;
        _dialogs = dialogs;
        _log = log;

        AudioLanguages = LanguageList("File default", settings.Current.PreferredAudioLanguage);
        SubtitleLanguages = LanguageList("Off", settings.Current.PreferredSubtitleLanguage);
        AudioLanguage = Find(AudioLanguages, settings.Current.PreferredAudioLanguage);
        SubtitleLanguage = Find(SubtitleLanguages, settings.Current.PreferredSubtitleLanguage);
        _ready = true;

        // Report where the key comes from, never the key itself
        if (!string.IsNullOrWhiteSpace(settings.Current.TmdbApiKey))
            (TmdbKeyStatus, HasTmdbKey) = ("Set in Settings", true);
        else if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar)))
            (TmdbKeyStatus, HasTmdbKey) = ("Loaded from .env (development)", true);
        else
            (TmdbKeyStatus, HasTmdbKey) = ("Not set", false);

        // Refresh counts and "last scanned" after every scan, whoever started it
        WeakReferenceMessenger.Default.Register<SettingsViewModel, LibraryChangedMessage>(
            this, static (vm, msg) => { _ = vm.LoadFoldersAsync(); });
    }

    public ObservableCollection<LibraryFolderRow> Folders { get; } = [];

    public string TmdbKeyStatus { get; }
    public bool HasTmdbKey { get; }

    public string DataFolder => AppPaths.Root;

    public string Version { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0]   // drop the "+commit" suffix the SDK appends
        ?? "unknown";

    public Task OnNavigatedToAsync(object? parameter) => LoadFoldersAsync();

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
    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"") { UseShellExecute = true });
}
