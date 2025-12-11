# EF Core 10 Parameter Limit Reproduction

Demonstrates a potential bug in EF Core 10 where the `OPENJSON` fallback is not applied when multiple `.Contains()` calls together exceed SQL Server's 2100 parameter limit.

## Background

EF Core 10 introduced [improved translation for parameterized collections](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/whatsnew#improved-translation-for-parameterized-collection). The new default translates collections to individual scalar parameters (`IN (@p0, @p1, ...)`), which provides better query plan caching and cardinality estimation. For large collections that would exceed SQL Server's 2100 parameter limit, EF Core falls back to `OPENJSON` to avoid runtime failures.

## The Problem

The `OPENJSON` fallback only considers each collection individually, not the combined parameter count across multiple collections in the same query.

| Scenario | Parameters | SQL Generated | Result |
|----------|------------|---------------|--------|
| Single collection, 2500 items | 2500 | `OPENJSON` | Works |
| Two collections, 1200 + 1500 items | 2700 | `IN (@p0, @p1, ...)` | Fails |

## Running Tests

```bash
dotnet test
```

Requires Docker for SQL Server test containers.

## Project Structure

```
EfCoreParameterLimitRepro.Tests/
├── SqlServerTestBase.cs                      # Shared test infrastructure
├── EfCoreContainsDocumentedBehaviorTests.cs  # Expected EF Core 10 behavior
└── EfCoreContainsParameterLimitBugTests.cs   # Bug reproduction & workaround
```

## Test Cases

### Documented Behavior (`EfCoreContainsDocumentedBehaviorTests.cs`)

Tests demonstrating expected EF Core 10 behavior:

- **SingleCollection_Under2100Items_UsesInClause** - Small collections use `IN` clause
- **SingleCollection_Over2100Items_UsesOpenJson** - Large collections automatically use `OPENJSON`
- **EfParameter_ForcesOpenJson_EvenForSmallCollections** - `EF.Parameter()` forces `OPENJSON`

### (Potential) Bug Reproduction (`EfCoreContainsParameterLimitBugTests.cs`)

Tests demonstrating the potential bug and workaround:

- **MultipleCollections_CombinedOver2100Items_DoesNotUseOpenJson_AndFails** - Bug: combined collections exceed limit but don't trigger `OPENJSON` fallback
- **Workaround_EfParameter_ForcesOpenJson_ForMultipleCollections** - Using `EF.Parameter()` prevents the exception, but the query planner loses cardinality information
- **Workaround_EfConstant_InlinesAsLiterals_ForMultipleCollections** - Using `EF.Constant()` prevents the exception by inlining values as literals, but causes query plan cache bloat

## Workarounds

### Option 1: `EF.Parameter()`

Forces `OPENJSON` translation. Query succeeds, but the query planner loses cardinality information.

```csharp
context.Items.Where(i =>
    EF.Parameter(listA).Contains(i.Code) &&
    EF.Parameter(listB).Contains(i.Code))
```

### Option 2: `EF.Constant()`

Inlines values as SQL literals. Query succeeds, but causes query plan cache bloat (each unique set of values = new cached plan).

```csharp
context.Items.Where(i =>
    EF.Constant(listA).Contains(i.Code) &&
    EF.Constant(listB).Contains(i.Code))
```

## Discussion

The EF Core documentation acknowledges that choosing between translation strategies (scalar parameters, JSON array, or inlined constants) requires knowledge about the data and workload—something EF Core cannot always determine automatically. This is why `EF.Parameter()`, `EF.Constant()`, and global configuration options exist.

The current workarounds require developers to either:
- Use `EF.Parameter()` or `EF.Constant()` preemptively (losing the query plan benefits of scalar parameters, or causing cache bloat)
- Change the global `ParameterTranslationMode` setting (affecting all queries)
- Check collection sizes at runtime and choose the query strategy dynamically (leading to caller code bloat)

### Potential Enhancement

If the query translation code is able to track the cumulative parameter count during translation, it would be helpful if it could fall back to `OPENJSON` when the count approaches SQL Server's 2100 limit—rather than generating SQL that is guaranteed to fail at runtime.

**EF Core already does this for single collections**. A single 2500-item collection automatically triggers the `OPENJSON` fallback. It would be consistent if multiple smaller collections that combine to exceed the limit received the same treatment.

Whether this is practical from an implementation standpoint is unclear, but the current behavior is somewhat unexpected given how single collections are handled, and caused some unfortunate surprises for us when upgrading to EF Core 10.

## References

- [EF Core 10 - Improved translation for parameterized collections](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-10.0/whatsnew#improved-translation-for-parameterized-collection)
