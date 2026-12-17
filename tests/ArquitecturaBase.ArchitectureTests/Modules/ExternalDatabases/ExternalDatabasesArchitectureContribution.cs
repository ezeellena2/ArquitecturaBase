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

    // The only external boundary is the read adapter that checks the SQL metadata. No review writer.
    public IReadOnlyCollection<ExternalCapabilityBoundary> ExternalCapabilityBoundaries =>
    [
        new("ArquitecturaBase.Application.Modules.ExternalDatabases.Channels.AssistantDatabaseSource",
            [typeof(IExternalDatabaseReader), typeof(IAssistantDatabaseQuery), typeof(IOptions<AssistantDatabaseOptions>)],
            typeof(IAssistantDatabaseQuery)),
    ];

}

public sealed class AssistantDatabaseBoundaryTests
{
    [Fact]
    public void The_database_adapter_exposes_only_structured_reads()
    {
        var method = Assert.Single(typeof(IAssistantDatabaseQuery).GetMethods());
        Assert.Equal("ReadAsync", method.Name);
        Assert.Equal([typeof(ExternalDatabaseTestRow), typeof(AssistantQuery), typeof(CancellationToken)],
            method.GetParameters().Select(p => p.ParameterType));
    }
}
