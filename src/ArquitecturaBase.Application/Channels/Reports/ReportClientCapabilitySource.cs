using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.Channels.Reports;

/// <summary>
/// «reports» once the installation has one, of the core or of a module: without any, the menu asks for nothing. The reports are scoped
/// and this source is a singleton read at startup, so it asks the container whether one is registered instead of resolving it.
/// </summary>
internal sealed class ReportClientCapabilitySource(IServiceProviderIsService services) : IClientCapabilitySource
{
    public IReadOnlyCollection<string> InstalledFeatures => services.IsService(typeof(IReportSource)) ? ["reports"] : [];
}
