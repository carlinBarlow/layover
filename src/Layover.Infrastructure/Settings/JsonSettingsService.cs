using System.Text.Json;
using Layover.Core;
using Layover.Core.Services;
using Layover.Core.Settings;

namespace Layover.Infrastructure.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/> as JSON. A missing or corrupt file gives defaults.</summary>
public sealed class JsonSettingsService : ISettingsService
{
    public const string TmdbApiKeyEnvVar = "TMDB_API_KEY";

    // Enums as names ("Original"), so the file stays readable; numbers written by older versions still load
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private readonly string _path;
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    /// <param name="path">Settings file to use; defaults to <see cref="AppPaths.Settings"/>. Tests pass a temp file.</param>
    public JsonSettingsService(string? path = null)
    {
        _path = path ?? AppPaths.Settings;
        Current = Load(_path);
    }

    public AppSettings Current { get; }

    public string? TmdbApiKey =>
        NullIfBlank(Current.TmdbApiKey) ?? NullIfBlank(Environment.GetEnvironmentVariable(TmdbApiKeyEnvVar));

    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // Write to a temp file, then swap it in, so a crash mid write never leaves a half written file
            var tmp = _path + ".tmp";
            await using (var stream = File.Create(tmp))
                await JsonSerializer.SerializeAsync(stream, Current, JsonOptions);
            File.Move(tmp, _path, overwrite: true);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return new AppSettings();
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // Keep the broken file for inspection; the next save writes fresh defaults
            File.Copy(path, path + ".corrupt", overwrite: true);
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
