using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Channels;

// `helpdesk`: the front shows «Soporte» only while the Jira connection is on. Off, the routes are gone too.
internal sealed class HelpdeskClientCapabilitySource(IOptions<HelpdeskOptions> options) : IClientCapabilitySource
{
    public IReadOnlyCollection<string> InstalledFeatures => options.Value.IsEnabled ? ["helpdesk"] : [];
}
