using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Layover.Core;
using Layover.Core.Services;
using Layover.Infrastructure.Settings;

namespace Layover.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    public SettingsViewModel(ISettingsService settings)
    {
        // Report where the key comes from, never the key itself
        if (!string.IsNullOrWhiteSpace(settings.Current.TmdbApiKey))
            (TmdbKeyStatus, HasTmdbKey) = ("Set in Settings", true);
        else if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar)))
            (TmdbKeyStatus, HasTmdbKey) = ("Loaded from .env (development)", true);
        else
            (TmdbKeyStatus, HasTmdbKey) = ("Not set", false);
    }

    public string TmdbKeyStatus { get; }
    public bool HasTmdbKey { get; }

    public string DataFolder => AppPaths.Root;

    public string Version { get; } =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            .Split('+')[0]   // drop the "+commit" suffix the SDK appends
        ?? "unknown";

    [RelayCommand]
    private void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"") { UseShellExecute = true });
}
