using Layover.Infrastructure.Settings;

namespace Layover.Infrastructure.Tests;

// Touches the TMDB_API_KEY environment variable, so these tests must not run in parallel with each other
[Collection(nameof(EnvironmentVariableCollection))]
public sealed class JsonSettingsServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "LayoverTests", Guid.NewGuid().ToString("N"));
    private readonly string? _originalEnvKey = Environment.GetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar);

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    public JsonSettingsServiceTests() =>
        Environment.SetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar, null);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar, _originalEnvKey);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var service = new JsonSettingsService(SettingsPath);

        Assert.Equal("en-US", service.Current.MetadataLanguage);
        Assert.True(service.Current.HardwareDecoding);
        Assert.True(service.Current.ScanOnStartup);
        Assert.Null(service.TmdbApiKey);
    }

    [Fact]
    public async Task Save_then_load_round_trips()
    {
        var first = new JsonSettingsService(SettingsPath);
        first.Current.MetadataLanguage = "fr-FR";
        first.Current.PreferredSubtitleLanguage = "eng";
        first.Current.Volume = 55;
        first.Current.HardwareDecoding = false;
        await first.SaveAsync();

        var second = new JsonSettingsService(SettingsPath);

        Assert.Equal("fr-FR", second.Current.MetadataLanguage);
        Assert.Equal("eng", second.Current.PreferredSubtitleLanguage);
        Assert.Equal(55, second.Current.Volume);
        Assert.False(second.Current.HardwareDecoding);
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public async Task File_default_audio_survives_a_restart()
    {
        // null means "the file's default track"; dropping it on save would bring back the "en" default
        var first = new JsonSettingsService(SettingsPath);
        first.Current.PreferredAudioLanguage = null;
        await first.SaveAsync();

        Assert.Null(new JsonSettingsService(SettingsPath).Current.PreferredAudioLanguage);
    }

    [Fact]
    public void Corrupt_file_gives_defaults_and_keeps_a_copy()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, "{ this is not json");

        var service = new JsonSettingsService(SettingsPath);

        Assert.Equal("en-US", service.Current.MetadataLanguage);
        Assert.True(File.Exists(SettingsPath + ".corrupt"));
    }

    [Fact]
    public void Api_key_falls_back_to_environment_variable()
    {
        Environment.SetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar, "from-env");

        var service = new JsonSettingsService(SettingsPath);

        Assert.Equal("from-env", service.TmdbApiKey);
    }

    [Fact]
    public void Api_key_from_settings_wins_over_environment_variable()
    {
        Environment.SetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar, "from-env");

        var service = new JsonSettingsService(SettingsPath);
        service.Current.TmdbApiKey = "from-settings";

        Assert.Equal("from-settings", service.TmdbApiKey);
    }

    [Fact]
    public void Blank_api_key_in_settings_is_ignored()
    {
        Environment.SetEnvironmentVariable(JsonSettingsService.TmdbApiKeyEnvVar, "from-env");

        var service = new JsonSettingsService(SettingsPath);
        service.Current.TmdbApiKey = "   ";

        Assert.Equal("from-env", service.TmdbApiKey);
    }
}

[CollectionDefinition(nameof(EnvironmentVariableCollection), DisableParallelization = true)]
public class EnvironmentVariableCollection;
