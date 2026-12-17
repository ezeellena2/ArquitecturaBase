using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.ArchitectureTests.Modules.ExternalDatabases;

internal sealed class ExternalDatabasesArchitectureContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<string> LockOwners => [];
    public IReadOnlyCollection<string> LockPrefixes => [];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    public IReadOnlyCollection<ExternalCapabilityBoundary> ExternalCapabilityBoundaries =>
    [
        new("ArquitecturaBase.Application.Modules.ExternalDatabases.Channels.SqlMcpCapabilitySource",
            [typeof(IOptionsMonitor<SqlMcpCatalog>), typeof(IExternalDatabaseReader), typeof(ISqlMcpCounter), typeof(ISqlMcpReader), typeof(IPermissionReader)]),
    ];
}

public sealed class SqlMcpCapabilityBoundaryTests
{
    [Fact]
    public void The_external_counter_can_only_return_a_count_and_the_connection_reader_cannot_write()
    {
        var read = Assert.Single(typeof(ISqlMcpReader).GetMethods());
        Assert.Equal(nameof(ISqlMcpReader.ReadAsync), read.Name);
        Assert.Equal(typeof(Task<SqlMcpPage>), read.ReturnType);
        var operation = Assert.Single(typeof(ISqlMcpCounter).GetMethods());
        Assert.Equal(nameof(ISqlMcpCounter.CountAsync), operation.Name);
        Assert.Equal(typeof(Task<long?>), operation.ReturnType);
        Assert.Equal(["FindAsync", "FindTestRowAsync", "ListAsync"],
            typeof(IExternalDatabaseReader).GetMethods().Select(method => method.Name).Order(StringComparer.Ordinal));
    }
}
