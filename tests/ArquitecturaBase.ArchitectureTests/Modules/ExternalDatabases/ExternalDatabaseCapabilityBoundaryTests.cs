using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.ExternalDatabases;

internal sealed class ExternalDatabaseArchitectureContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<string> LockOwners => [];
    public IReadOnlyCollection<string> LockPrefixes => [];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    public IReadOnlyCollection<ExternalCapabilityBoundary> ExternalCapabilityBoundaries =>
    [
        new("ArquitecturaBase.Application.Modules.ExternalDatabases.Channels.ExternalQueryCapabilitySource",
            [typeof(IExternalDatabaseReader), typeof(IExternalDatabaseVerificationService), typeof(IExternalQuerySession), typeof(IPermissionReader)],
            typeof(IExternalDatabaseVerificationService)),
    ];
}

public sealed class ExternalDatabaseCapabilityBoundaryTests
{
    [Fact]
    public void The_personal_reader_can_only_verify_the_connection_and_read()
    {
        Assert.Equal(["TestAsync"], typeof(IExternalDatabaseVerificationService).GetMethods().Select(m => m.Name));
        Assert.Empty(typeof(IExternalDatabaseVerificationService).GetInterfaces());
        Assert.Equal(["DescribeAsync", "QueryAsync", "SearchAsync"], typeof(IExternalQuerySession).GetMethods()
            .Select(m => m.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["FindAsync", "FindByCodeAsync", "FindTestRowAsync", "ListAsync"], typeof(IExternalDatabaseReader).GetMethods()
            .Select(m => m.Name).Order(StringComparer.Ordinal));
    }
}
