using Layover.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Layover.Infrastructure.Tests;

/// <summary>
/// An in memory SQLite database with the real migrations applied. It lives as long as this object,
/// because an in memory database disappears when its last connection closes.
/// </summary>
public sealed class TestDatabase : IDbContextFactory<LayoverDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly DbContextOptions<LayoverDbContext> _options;

    private TestDatabase()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<LayoverDbContext>().UseSqlite(_connection).Options;
    }

    public static async Task<TestDatabase> CreateAsync()
    {
        var db = new TestDatabase();
        await LayoverDatabase.InitializeAsync(db);
        return db;
    }

    public LayoverDbContext CreateDbContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}
