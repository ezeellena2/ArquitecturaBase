using System.Data;
using System.Data.Common;
using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// EC-D1: prohíbe en toda la aplicación llamadas SQL o LINQ sincrónicas sobre <see cref="DbContext"/>,
/// <see cref="IDbCommand"/> o <see cref="IQueryable"/> (<c>ExecuteSql</c>, <c>ExecuteSqlRaw</c>, <c>SaveChanges</c>,
/// <c>IDbCommand.Execute*</c>, <c>Queryable.{Count,LongCount,Any,All,First*,Single*}</c> y <c>ToList</c>/<c>ToArray</c> sobre
/// <see cref="IQueryable"/>), distinguiendo las invocaciones reales de los árboles de expresión traducidos por EF Core.
/// </summary>
public sealed class SynchronousPersistenceCallTests
{
    private const string RelationalDatabaseFacadeExtensions =
        "Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions";

    private static readonly Assembly[] Scanned =
    [
        Assembly.Load("ArquitecturaBase.Application"),
        Assembly.Load("ArquitecturaBase.Infrastructure"),
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    private static readonly string[] SynchronousSqlMethods =
    [
        "ExecuteSql",
        "ExecuteSqlRaw",
        "ExecuteSqlInterpolated",
    ];

    private static readonly string[] SynchronousDbCommandMethods =
    [
        nameof(IDbCommand.ExecuteNonQuery),
        nameof(IDbCommand.ExecuteReader),
        nameof(IDbCommand.ExecuteScalar),
    ];

    private static readonly string[] SynchronousQueryableMethods =
    [
        nameof(Queryable.Count),
        nameof(Queryable.LongCount),
        nameof(Queryable.Any),
        nameof(Queryable.All),
        nameof(Queryable.First),
        nameof(Queryable.FirstOrDefault),
        nameof(Queryable.Single),
        nameof(Queryable.SingleOrDefault),
        nameof(Queryable.Last),
        nameof(Queryable.LastOrDefault),
        nameof(Queryable.ElementAt),
        nameof(Queryable.ElementAtOrDefault),
        nameof(Queryable.Contains),
        nameof(Queryable.Min),
        nameof(Queryable.Max),
        nameof(Queryable.Sum),
        nameof(Queryable.Average),
    ];

    [Fact]
    public void Detector_catches_every_synchronous_persistence_control_and_allows_expression_trees_and_in_memory_linq()
    {
        var findings = FindViolations([typeof(SynchronousPersistenceCallTests).Assembly]);
        var owners = findings.Select(call => call.Owner).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(typeof(SyncExecuteSqlControl).FullName!, owners);
        Assert.Contains(typeof(SyncExecuteSqlRawControl).FullName!, owners);
        Assert.Contains(typeof(SyncSaveChangesControl).FullName!, owners);
        Assert.Contains(typeof(SyncDbCommandControl).FullName!, owners);
        Assert.Contains(typeof(SyncQueryableOperatorsControl).FullName!, owners);
        Assert.Contains(typeof(SyncQueryableToListControl).FullName!, owners);

        var operatorMethods = findings
            .Where(call => call.Owner == typeof(SyncQueryableOperatorsControl).FullName)
            .Select(call => call.Method)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Superset(
            new HashSet<string>(StringComparer.Ordinal)
            {
                nameof(Queryable.Count),
                nameof(Queryable.LongCount),
                nameof(Queryable.Any),
                nameof(Queryable.All),
                nameof(Queryable.First),
                nameof(Queryable.FirstOrDefault),
                nameof(Queryable.Single),
                nameof(Queryable.SingleOrDefault),
            },
            operatorMethods);

        var materializations = findings
            .Where(call => call.Owner == typeof(SyncQueryableToListControl).FullName)
            .Select(call => call.Method)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([nameof(Enumerable.ToArray), nameof(Enumerable.ToList)], materializations);

        Assert.DoesNotContain(typeof(AsyncAndExpressionTreeAllowedControl).FullName!, owners);
    }

    [Fact]
    public void Production_assemblies_do_not_execute_synchronous_sql_or_queryable_calls()
    {
        var violations = FindViolations(Scanned)
            .Select(call => $"{call.Owner} -> {call.DeclaringType}.{call.Method}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            violations.Length == 0,
            "Synchronous SQL or IQueryable execution is forbidden (use async equivalents with CancellationToken): "
            + string.Join(", ", violations));
    }

    private static IReadOnlyList<CallSites.Call> FindViolations(IReadOnlyCollection<Assembly> assemblies)
    {
        var queryableType = typeof(Queryable).FullName!;
        var executed = assemblies.SelectMany(CallSites.ExecutedCalls).ToArray();

        var sqlAndQueryable = executed.Where(call =>
            (call.DeclaringType == RelationalDatabaseFacadeExtensions
                && SynchronousSqlMethods.Contains(call.Method, StringComparer.Ordinal))
            || (call.DeclaringType == queryableType
                && SynchronousQueryableMethods.Contains(call.Method, StringComparer.Ordinal)));

        var saveChanges = assemblies.SelectMany(assembly =>
            CallSites.ExecutedCallsThatCanReach(assembly, typeof(DbContext), [nameof(DbContext.SaveChanges)]));

        var dbCommands = assemblies.SelectMany(assembly =>
            CallSites.ExecutedCallsThatCanReach(
                assembly,
                typeof(IDbCommand),
                SynchronousDbCommandMethods,
                includeUnrelatedInterfaces: false))
            .Concat(assemblies.SelectMany(assembly =>
                CallSites.ExecutedCallsThatCanReach(
                    assembly,
                    typeof(DbCommand),
                    SynchronousDbCommandMethods,
                    includeUnrelatedInterfaces: false)));

        var materializations = assemblies.SelectMany(CallSites.SynchronousQueryableMaterializations);

        return [.. sqlAndQueryable, .. saveChanges, .. dbCommands, .. materializations];
    }
}
