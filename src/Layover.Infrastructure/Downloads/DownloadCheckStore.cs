using System.Text.Json;
using System.Text.Json.Serialization;
using Layover.Core;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.Infrastructure.Downloads;

/// <summary><see cref="IDownloadCheckStore"/> as a small JSON file in the data folder.</summary>
public sealed class DownloadCheckStore(ILogger<DownloadCheckStore> log, TimeProvider? clock = null, string? path = null) : IDownloadCheckStore
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(60);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly string _path = path ?? AppPaths.DownloadChecks;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<DownloadCheck>> GetAllAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { return await ReadAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task AddAsync(DownloadCheck check, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var all = (await ReadAsync(ct)).ToList();
            var index = all.FindIndex(c => c.DownloadId == check.DownloadId);
            if (index < 0) all.Add(check);
            else
            {
                var old = all[index];
                all[index] = old with
                {
                    Paths = old.Paths.Concat(check.Paths).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Missing = old.Missing.Concat(check.Missing).Distinct().ToList(),
                };
            }
            await WriteAsync(all, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task RemoveAsync(string downloadId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var all = await ReadAsync(ct);
            if (all.Any(c => c.DownloadId == downloadId)) await WriteAsync(all.Where(c => c.DownloadId != downloadId).ToList(), ct);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Everything not too old. A missing or unreadable file is an empty list.</summary>
    private async Task<IReadOnlyList<DownloadCheck>> ReadAsync(CancellationToken ct)
    {
        if (!File.Exists(_path)) return [];
        try
        {
            await using var stream = File.OpenRead(_path);
            var all = await JsonSerializer.DeserializeAsync<List<DownloadCheck>>(stream, Json, ct) ?? [];
            var cutoff = _clock.GetUtcNow().UtcDateTime - KeepFor;
            return all.Where(c => c.CheckedUtc >= cutoff).ToList();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            log.LogWarning("Couldn't read {File}, starting afresh: {Reason}", Path.GetFileName(_path), ex.Message);
            return [];
        }
    }

    private async Task WriteAsync(IReadOnlyList<DownloadCheck> all, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        await using (var stream = File.Create(temp))
            await JsonSerializer.SerializeAsync(stream, all, Json, ct);
        File.Move(temp, _path, overwrite: true);
    }
}
