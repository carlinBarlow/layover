using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Layover.Infrastructure.Data;

/// <summary>Lets "dotnet ef migrations add" build the context without starting the WPF app.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LayoverDbContext>
{
    public LayoverDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<LayoverDbContext>()
            .UseSqlite("Data Source=design.db")
            .Options);
}
