using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppDispatchTests
{
    [Fact]
    public void Missing_credentials_keep_the_routes_but_do_not_start_consumers()
    {
        var services = new ServiceCollection();
        services.AddWhatsAppInfrastructure(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        var routes = provider.GetServices<DispatchRoute>().ToArray();
        Assert.Equal(6, routes.Length);
        Assert.All(routes, route => Assert.False(route.Consume));
    }
}
