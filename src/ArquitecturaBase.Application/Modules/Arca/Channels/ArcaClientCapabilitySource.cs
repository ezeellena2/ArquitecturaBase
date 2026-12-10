using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Modules.Arca.Channels;

internal sealed class ArcaClientCapabilitySource : IClientCapabilitySource
{
    public IReadOnlyCollection<string> InstalledFeatures => ["arca"];
}
