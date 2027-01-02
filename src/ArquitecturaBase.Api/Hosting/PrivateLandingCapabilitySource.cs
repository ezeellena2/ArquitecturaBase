using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Api.Hosting;

/// <summary>Tells the SPA which private module brings the landing of this installation (ADR 0048), by its opaque id.</summary>
internal sealed class PrivateLandingCapabilitySource(string module) : IClientCapabilitySource
{
    internal const string Prefix = "private-landing:";

    public IReadOnlyCollection<string> InstalledFeatures { get; } = [Prefix + module];
}
