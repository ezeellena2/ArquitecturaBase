using ArquitecturaBase.Api.IntegrationTests.Contracts;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

internal sealed class WhatsAppTestModule : IApiTestModule
{
    public void ConfigureSettings(IWebHostBuilder builder) => ApiFactory.ConfigureWhatsAppSettings(builder);

    public void EnableBackgroundProcessing(IWebHostBuilder builder) =>
        builder
            .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
            .UseSetting("WhatsApp:ProcessInboundInBackground", "true")
            .UseSetting("WhatsApp:ProcessOutgoingInBackground", "true")
            .UseSetting("WhatsApp:ProcessFlowsInBackground", "true");
    public void ConfigureServices(ApiFactory factory, IServiceCollection services)
    {
        factory.ConfigureWhatsAppServices(services);
        services.AddSingleton<IStructuredFormAppPreviewDriver, StructuredFormAppPreviewDriver>();
    }
    public IReadOnlyCollection<string> Routes => ExplicitRouteInventoryTests.InstalledWhatsAppRoutes;

    // R8: Configuración › WhatsApp y el agente principal se leen de Redis.
    public IReadOnlyCollection<string> CachedSingletonTables => ["WhatsAppSettings", "WhatsAppAssistantAgents"];

    // R4 (NoExternalCallsOnScreenReadTests): la pantalla de conexión pregunta a Meta por el número cada vez que se abre (AB-361).
    public IReadOnlyCollection<string> KnownExternalScreenReads => ["/api/whatsapp/settings/connection"];
}
