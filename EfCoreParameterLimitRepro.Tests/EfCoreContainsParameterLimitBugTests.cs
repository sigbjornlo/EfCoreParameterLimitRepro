using Microsoft.EntityFrameworkCore;
using AwesomeAssertions;

namespace EfCoreParameterLimitRepro.Tests;

/// <summary>
/// Demonstrates potential bug: OPENJSON optimization is not applied when
/// multiple collections' combined parameters exceed 2100, even though
/// each individual collection is under the threshold.
/// </summary>
public class EfCoreContainsParameterLimitBugTests : SqlServerTestBase
{
    [Fact]
    public async Task MultipleCollections_CombinedOver2100Items_DoesNotUseOpenJson_AndFails()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        // Each collection is under 2100, but combined they exceed the limit
        var listA = Enumerable.Range(0, 1200).Select(i => $"A_{i}").ToList();
        var listB = Enumerable.Range(0, 1500).Select(i => $"B_{i}").ToList();
        // Total: 2700 parameters - exceeds SQL Server's 2100 limit

        var query = context.Items.Where(i => listA.Contains(i.Code) && listB.Contains(i.Code));
        var sql = query.ToQueryString();

        // BUG: EF Core 10 does NOT use OPENJSON when multiple collections are involved
        sql.Should().NotContain("OPENJSON");

        // Query fails at runtime with SqlException
        var act = () => query.CountAsync();
        await act.Should().ThrowAsync<Microsoft.Data.SqlClient.SqlException>()
            .WithMessage("*too many parameters*2100*");
    }

    [Fact]
    public async Task Workaround_EfParameter_ForcesOpenJson_ForMultipleCollections()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var listA = Enumerable.Range(0, 1200).Select(i => $"A_{i}").ToList();
        var listB = Enumerable.Range(0, 1500).Select(i => $"B_{i}").ToList();

        // Workaround: Use EF.Parameter to force OPENJSON
        var query = context.Items.Where(i =>
            EF.Parameter(listA).Contains(i.Code) &&
            EF.Parameter(listB).Contains(i.Code));
        var sql = query.ToQueryString();

        // With EF.Parameter, OPENJSON is used
        sql.Should().Contain("OPENJSON");

        // Query succeeds
        var count = await query.CountAsync();
        count.Should().Be(0);
    }

    [Fact]
    public async Task Workaround_EfConstant_InlinesAsLiterals_ForMultipleCollections()
    {
        await using var context = CreateContext();
        await context.Database.EnsureCreatedAsync();

        var listA = Enumerable.Range(0, 1200).Select(i => $"A_{i}").ToList();
        var listB = Enumerable.Range(0, 1500).Select(i => $"B_{i}").ToList();

        // Workaround: Use EF.Constant to inline values as literals (no parameters)
        var query = context.Items.Where(i =>
            EF.Constant(listA).Contains(i.Code) &&
            EF.Constant(listB).Contains(i.Code));
        var sql = query.ToQueryString();

        // With EF.Constant, values are inlined as literals
        sql.Should().NotContain("OPENJSON");
        sql.Should().Contain(" IN (");
        sql.Should().Contain("N'A_0'"); // Literals, not parameters

        // Query succeeds - no parameter limit because values are inlined
        var count = await query.CountAsync();
        count.Should().Be(0);
    }
}
