using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskClientCapabilitySourceTests
{
    [Fact]
    public void On_the_front_offers_the_support_section()
    {
        var options = new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = "https://soporte.atlassian.net" } };

        Assert.Equal(["helpdesk"], new HelpdeskClientCapabilitySource(Options.Create(options)).InstalledFeatures);
    }

    [Fact]
    public void Off_it_contributes_nothing()
    {
        Assert.Empty(new HelpdeskClientCapabilitySource(Options.Create(new HelpdeskOptions())).InstalledFeatures);
    }
}
