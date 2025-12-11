using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace EfCoreParameterLimitRepro.Tests;

/// <summary>
/// Documents expected EF Core 10 behavior for Contains() with collections.
/// </summary>
public class EfCoreContainsDocumentedBehaviorTests : SqlServerTestBase
{
    [Fact]
    public async Task SingleCollection_Under2100Items_UsesInClause()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var smallList = Enumerable.Range(0, 100).Select(i => $"CODE_{i}").ToList();

        var query = context.Items.Where(i => smallList.Contains(i.Code));
        var sql = query.ToQueryString();

        // EF Core 10 uses IN clause for small collections
        sql.Should().NotContain("OPENJSON");
        sql.Should().Contain(" IN (");

        var count = await query.CountAsync();
        count.Should().Be(0);
    }

    [Fact]
    public async Task SingleCollection_Over2100Items_UsesOpenJson()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var largeList = Enumerable.Range(0, 2500).Select(i => $"CODE_{i}").ToList();

        var query = context.Items.Where(i => largeList.Contains(i.Code));
        var sql = query.ToQueryString();

        // EF Core 10 automatically uses OPENJSON for large collections
        sql.Should().Contain("OPENJSON");

        var count = await query.CountAsync();
        count.Should().Be(0);
    }

    [Fact]
    public async Task EfParameter_ForcesOpenJson_EvenForSmallCollections()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var smallList = Enumerable.Range(0, 10).Select(i => $"CODE_{i}").ToList();

        // EF.Parameter forces OPENJSON regardless of collection size
        var query = context.Items.Where(i => EF.Parameter(smallList).Contains(i.Code));
        var sql = query.ToQueryString();

        sql.Should().Contain("OPENJSON");

        var count = await query.CountAsync();
        count.Should().Be(0);
    }
}