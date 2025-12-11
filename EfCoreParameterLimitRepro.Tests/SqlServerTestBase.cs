using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;

namespace EfCoreParameterLimitRepro.Tests;

public class Item
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

public class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<Item> Items => Set<Item>();
}

public abstract class SqlServerTestBase : IAsyncLifetime
{
    static SqlServerTestBase()
    {
        // Not part of the repro, but required for Testcontainers to work properly on my machine
        Environment.SetEnvironmentVariable("DOCKER_API_VERSION", "1.43");
    }

    private readonly MsSqlContainer _container = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2019-latest")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    protected TestDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer(_container.GetConnectionString())
            .Options;
        return new TestDbContext(options);
    }
}