using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal sealed class ExternalDatabasesClientCapabilitySource : IClientCapabilitySource
{
    public IReadOnlyCollection<string> InstalledFeatures => ["external-databases"];
}
