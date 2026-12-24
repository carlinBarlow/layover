using Layover.Core.Downloads;
using Layover.Core.Services;
using Layover.Infrastructure.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace Layover.Infrastructure.Tests;

public sealed class DownloadCheckStoreTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private readonly TempFolder _temp = new();
    private readonly Clock _clock = new(Now);
    private readonly DownloadCheckStore _store;

    public DownloadCheckStoreTests() =>
        _store = new DownloadCheckStore(NullLogger<DownloadCheckStore>.Instance, _clock, _temp.PathOf("download-checks.json"));

    public void Dispose() => _temp.Dispose();

    private static DownloadCheck Check(string id, string path, string missing = "English subtitles", DateTime? when = null) =>
        new(ArrApp.Sonarr, id, "Frieren S01E01", [path], [missing], when ?? Now);

    [Fact]
    public async Task A_missing_file_is_an_empty_list() => Assert.Empty(await _store.GetAllAsync());

    [Fact]
    public async Task Checks_are_kept_between_runs()
    {
        await _store.AddAsync(Check("A", @"F:\TV\Frieren\S01E01.mkv"));

        var again = new DownloadCheckStore(NullLogger<DownloadCheckStore>.Instance, _clock, _temp.PathOf("download-checks.json"));
        var check = Assert.Single(await again.GetAllAsync());
        Assert.Equal(("A", ArrApp.Sonarr), (check.DownloadId, check.App));
        Assert.True(check.Covers(@"f:\tv\frieren\s01e01.mkv"));          // Windows paths ignore case
        Assert.Equal("This download arrived without English subtitles.", check.Warning);
    }

    [Fact]
    public async Task Files_from_the_same_download_join_one_check()
    {
        await _store.AddAsync(Check("PACK", @"F:\TV\Frieren\S01E01.mkv"));
        await _store.AddAsync(Check("PACK", @"F:\TV\Frieren\S01E02.mkv", "Japanese audio"));
        await _store.AddAsync(Check("PACK", @"F:\TV\Frieren\S01E02.mkv"));

        var check = Assert.Single(await _store.GetAllAsync());
        Assert.Equal(2, check.Paths.Count);
        Assert.Equal(["English subtitles", "Japanese audio"], check.Missing);
    }

    [Fact]
    public async Task Remove_forgets_one_download()
    {
        await _store.AddAsync(Check("A", @"F:\a.mkv"));
        await _store.AddAsync(Check("B", @"F:\b.mkv"));

        await _store.RemoveAsync("A");
        await _store.RemoveAsync("not there");

        Assert.Equal(["B"], (await _store.GetAllAsync()).Select(c => c.DownloadId));
    }

    [Fact]
    public async Task Old_checks_are_dropped()
    {
        await _store.AddAsync(Check("OLD", @"F:\old.mkv", when: Now.AddDays(-61)));
        await _store.AddAsync(Check("NEW", @"F:\new.mkv", when: Now.AddDays(-59)));

        Assert.Equal(["NEW"], (await _store.GetAllAsync()).Select(c => c.DownloadId));
    }

    [Fact]
    public async Task A_damaged_file_starts_afresh()
    {
        await File.WriteAllTextAsync(_temp.PathOf("download-checks.json"), "{ not json");

        Assert.Empty(await _store.GetAllAsync());
        await _store.AddAsync(Check("A", @"F:\a.mkv"));
        Assert.Single(await _store.GetAllAsync());
    }

    private sealed class Clock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
