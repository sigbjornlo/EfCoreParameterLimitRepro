using Microsoft.EntityFrameworkCore;
using AwesomeAssertions;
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

/// <summary>
/// Demonstrates EF Core 10 bug(?): OPENJSON is used for single large collections,
/// but NOT for multiple collections whose combined parameters exceed 2100.
/// </summary>
public class EfCoreContainsParameterTests : IAsyncLifetime
{
    static EfCoreContainsParameterTests()
    {
        Environment.SetEnvironmentVariable("DOCKER_API_VERSION", "1.43");
    }
    
    private readonly MsSqlContainer _container = new MsSqlBuilder()
        .WithImage("mcr.microsoft.com/mssql/server:2019-latest")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();
    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    private TestDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer(_container.GetConnectionString())
            .Options;
        return new TestDbContext(options);
    }

    [Fact]
    public async Task SingleCollection_Over2100Items_UsesOpenJson_AndSucceeds()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var largeList = Enumerable.Range(0, 2500).Select(i => $"CODE_{i}").ToList();

        var query = context.Items.Where(i => largeList.Contains(i.Code));
        var sql = query.ToQueryString();

        // EF Core 10 correctly uses OPENJSON for single large collection
        sql.Should().Contain("OPENJSON");

        // Query succeeds at runtime
        var count = await query.CountAsync();
        count.Should().Be(0);
    }

    [Fact]
    public async Task MultipleCollections_SumOver2100Items_DoesNotUseOpenJson_AndFails()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var listA = Enumerable.Range(0, 1200).Select(i => $"A_{i}").ToList();
        var listB = Enumerable.Range(0, 1500).Select(i => $"B_{i}").ToList();
        // Total: 2700 parameters - exceeds SQL Server's 2100 limit

        var query = context.Items.Where(i => listA.Contains(i.Code) && listB.Contains(i.Code));
        var sql = query.ToQueryString();

        // BUG:(?) EF Core 10 does NOT use OPENJSON for multiple collections
        sql.Should().NotContain("OPENJSON");

        // Query fails at runtime with SqlException
        var act = () => query.CountAsync();
        await act.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*too many parameters*2100*");
    }

    [Fact]
    public async Task SingleCollection_Under2100Items_UsesInClause_AndSucceeds()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var smallList = Enumerable.Range(0, 100).Select(i => $"CODE_{i}").ToList();

        var query = context.Items.Where(i => smallList.Contains(i.Code));
        var sql = query.ToQueryString();

        // EF Core 10 uses IN clause for small collections (not OPENJSON)
        sql.Should().NotContain("OPENJSON");
        sql.Should().Contain(" IN (");

        // Query succeeds at runtime
        var count = await query.CountAsync();
        count.Should().Be(0);
    }

    /// <summary>
    /// EF.Parameter forces parameterized values, triggering OPENJSON even for small collections.
    /// </summary>
    [Fact]
    public async Task SmallCollection_WithEfParameter_ForcesOpenJson()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var smallList = Enumerable.Range(0, 10).Select(i => $"CODE_{i}").ToList();

        // EF.Parameter forces parameterized treatment, which triggers OPENJSON
        var query = context.Items.Where(i => EF.Parameter(smallList).Contains(i.Code));
        var sql = query.ToQueryString();

        // EF.Parameter triggers OPENJSON even for small collections
        sql.Should().Contain("OPENJSON");

        // Query succeeds at runtime
        var count = await query.CountAsync();
        count.Should().Be(0);
    }
}
