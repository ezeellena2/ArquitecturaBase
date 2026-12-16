using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

public sealed class HelpdeskDispatchRegistrationTests
{
    [Fact]
    public void Missing_credentials_keep_the_routes_but_do_not_start_consumers()
    {
        var services = new ServiceCollection();
        services.AddHelpdeskInfrastructure(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        var routes = provider.GetServices<DispatchRoute>().ToArray();
        Assert.Equal(2, routes.Length);
        Assert.All(routes, route => Assert.False(route.Consume));
    }
}
