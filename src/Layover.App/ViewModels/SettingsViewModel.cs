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
using Layover.Core.Services;
using Layover.Infrastructure.Settings;
using Microsoft.Extensions.Logging;

namespace Layover.App.ViewModels;

public partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private readonly ILibraryFolderService _folders;
    private readonly ILibraryScanner _scanner;
    private readonly IDialogService _dialogs;
    private readonly ILogger<SettingsViewModel> _log;

    [ObservableProperty]
    private bool _hasFolders;

    public SettingsViewModel(ISettingsService settings, ILibraryFolderService folders, ILibraryScanner scanner,
                             IDialogService dialogs, ILogger<SettingsViewModel> log)
    {
        _folders = folders;
        _scanner = scanner;
        _dialogs = dialogs;
        _log = log;

        // Report where the key comes from, never the key itself
        if (!string.IsNullOrWhiteSpace(settings.Current.TmdbApiKey))
            (TmdbKeyStatus, HasTmdbKey) = ("Set in Settings", true);
        else if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar)))
            (TmdbKeyStatus, HasTmdbKey) = ("Loaded from .env (development)", true);
        else
            (TmdbKeyStatus, HasTmdbKey) = ("Not set", false);

        // Refresh counts and "last scanned" after every scan, whoever started it
        WeakReferenceMessenger.Default.Register<SettingsViewModel, LibraryScanCompletedMessage>(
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
