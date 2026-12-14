using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// R6, persistencia async y archivos por stream (paso 16 de la revisión integral del 12/12). Suma a lo que prohíbe
/// <see cref="SynchronousPersistenceCallTests"/> las otras formas de leer la base sincrónicamente: <c>ToDictionary</c>,
/// <c>ToHashSet</c>, <c>ToLookup</c> o <c>AsEnumerable</c> sobre un <see cref="IQueryable"/>, un <c>foreach</c> sobre él y
/// <c>Find</c> de <see cref="DbSet{TEntity}"/> o <see cref="DbContext"/>. Bloquean un hilo de Kestrel sin poder cancelar. También
/// prohíbe que la Api copie entero a un arreglo un archivo que recibe (<c>MemoryStream.ToArray</c> junto a <see cref="IFormFile"/>).
/// </summary>
public sealed class AsyncPersistenceAndStreamingTests
{
    private static readonly Assembly[] Scanned =
    [
        Assembly.Load("ArquitecturaBase.Application"),
        Assembly.Load("ArquitecturaBase.Infrastructure"),
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    private static readonly string[] EnumeratingMethods =
    [
        nameof(Enumerable.ToDictionary),
        nameof(Enumerable.ToHashSet),
        nameof(Enumerable.ToLookup),
        nameof(Enumerable.AsEnumerable),
    ];

    private static readonly HashSet<string> TrackedFindOwners = new(StringComparer.Ordinal)
    {
        "Microsoft.EntityFrameworkCore.DbSet`1",
        typeof(DbContext).FullName!,
    };

    [Fact]
    public void Detector_catches_every_synchronous_read_control_and_allows_async_and_in_memory_enumeration()
    {
        var findings = FindSynchronousReads([typeof(AsyncPersistenceAndStreamingTests).Assembly])
            .ToLookup(call => call.Owner, call => call.Method, StringComparer.Ordinal);

        Assert.Equal([nameof(Enumerable.ToDictionary)], findings[typeof(SyncToDictionaryControl).FullName!]);
        Assert.Equal([nameof(Enumerable.ToHashSet)], findings[typeof(SyncToHashSetControl).FullName!]);
        Assert.Equal(["GetEnumerator"], findings[typeof(SyncForeachControl).FullName!]);
        Assert.Equal(["Find", "Find"], findings[typeof(SyncFindControl).FullName!]);
        Assert.Empty(findings[typeof(AsyncEnumerationAllowedControl).FullName!]);
    }

    [Fact]
    public void Production_assemblies_do_not_enumerate_queries_or_find_entities_synchronously()
    {
        var violations = FindSynchronousReads(Scanned)
            .Select(call => $"{call.Owner} -> {call.DeclaringType}.{call.Method}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(violations.Length == 0,
            "Synchronous enumeration of a query is forbidden (use ToDictionaryAsync, ToHashSetAsync, AsAsyncEnumerable or FindAsync "
            + "with the CancellationToken): " + string.Join(", ", violations));
    }

    [Fact]
    public void The_api_streams_the_files_it_receives_instead_of_copying_them_to_an_array()
    {
        Assert.Equal([typeof(UploadCopiedToArrayControl).FullName!],
            UploadCopiers([typeof(AsyncPersistenceAndStreamingTests).Assembly]));
        Assert.Empty(UploadCopiers([Assembly.Load("ArquitecturaBase.Api")]));
    }

    private static IReadOnlyList<CallSites.Call> FindSynchronousReads(IReadOnlyCollection<Assembly> assemblies) =>
    [
        .. assemblies.SelectMany(assembly => CallSites.SynchronousQueryableEnumerations(assembly, EnumeratingMethods)),
        .. assemblies.SelectMany(CallSites.ExecutedCalls)
            .Where(call => call.Method == "Find" && TrackedFindOwners.Contains(call.DeclaringType.Split('<')[0])),
    ];

    private static string[] UploadCopiers(IReadOnlyCollection<Assembly> assemblies)
    {
        var receivesFiles = assemblies.SelectMany(CallSites.TypeUses)
            .Where(use => use.Type == typeof(IFormFile).FullName)
            .Select(use => use.Owner)
            .ToHashSet(StringComparer.Ordinal);

        return
        [
            .. assemblies.SelectMany(CallSites.Calls)
                .Where(call => call.DeclaringType == typeof(MemoryStream).FullName && call.Method == nameof(MemoryStream.ToArray)
                    && receivesFiles.Contains(call.Owner))
                .Select(call => call.Owner)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }
}
