using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

public sealed class RabbitConfigurationTests
{
    [Theory]
    [InlineData(null, "amqp://localhost", null)]
    [InlineData("00000000-0000-0000-0000-000000000000", "amqp://localhost", null)]
    [InlineData("3ff46c25-721c-4961-be02-9da14b755220", null, null)]
    [InlineData("3ff46c25-721c-4961-be02-9da14b755220", "https://localhost", null)]
    [InlineData("3ff46c25-721c-4961-be02-9da14b755220", "amqps://localhost", "other")]
    public void An_invalid_configuration_cannot_activate_another_transport(string? origin, string? broker, string? transport)
    {
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => services.AddMessaging(Settings(origin, broker, transport)));
        Assert.DoesNotContain(services, entry => entry.ServiceType == typeof(IHostedService));
    }

    [Fact]
    public void A_broker_and_origin_require_no_transport_selector()
    {
        var services = new ServiceCollection();
        services.AddMessaging(Settings(Guid.NewGuid().ToString("N"), "amqps://localhost", null));
        Assert.Single(services, entry => entry.ServiceType == typeof(RabbitDispatch));
        Assert.Single(services, entry => entry.ServiceType == typeof(IHostedService) &&
            entry.ImplementationFactory?.Method.ReturnType == typeof(RabbitDispatch));
    }

    [Fact]
    public void Repeating_a_route_keeps_one_subscription_and_rejects_conflicting_settings()
    {
        var services = new ServiceCollection();
        void Register(string queue, bool consume) =>
            services.AddNotification<WidgetTouched, WidgetTouchedHandler>(queue, consume, static (handler, signal, _) =>
            {
                handler.Handle(signal);
                return Task.CompletedTask;
            });

        Register("widgets", true);
        Register("widgets", true);
        Assert.Throws<InvalidOperationException>(() => Register("another-queue", true));
        Assert.Throws<InvalidOperationException>(() => Register("widgets", false));

        using var provider = services.BuildServiceProvider();
        var route = Assert.Single(provider.GetServices<DispatchRoute>());
        Assert.Equal("widgets", route.Name);
        Assert.True(route.Consume);
    }

    private static IConfiguration Settings(string? origin, string? broker, string? transport) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:appdb"] = "Host=localhost;Database=unused",
            ["ConnectionStrings:rabbitmq"] = broker,
            ["Messaging:Origin"] = origin,
            ["Messaging:Transport"] = transport,
        }).Build();
}
