using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La Api de los tests corre con Soporte prendido, contra un sitio de Jira inventado: el cliente habla con un
/// <see cref="SimulatedJira"/> propio de cada host y ningún test llama a Jira. El worker del envío no corre solo: lo corre
/// cada test que lo prueba, como la cola de ARCA, así no toca los pedidos que siembran los demás. Los que apagan el
/// módulo, lo dejan a medias o comparten un Jira entre hosts lo hacen con WithWebHostBuilder. Lleva el inventario de las
/// rutas del módulo.
/// </summary>
internal sealed class HelpdeskTestModule : IApiTestModule
{
    public const string ApiToken = "helpdesk-test-token";
    public const string AccountEmail = "soporte@example.com";

    /// <summary>La carpeta de los ejemplos HTTP para el front, propia de Soporte; la copia `copy-helpdesk-http-fixtures.ps1`.</summary>
    public const string HttpExamplesOutput = "HELPDESK_HTTP_OUTPUT";

    // AB-347: los pedidos propios o seguidos, por un OR con subconsulta.
    public IReadOnlyCollection<string> KnownUnindexedReads => ["/api/helpdesk/requests → HelpdeskRequests"];

    public IReadOnlyCollection<string> Routes => ["GET /api/helpdesk/requests", "GET /api/helpdesk/requests/similar", "POST /api/helpdesk/requests", "POST /api/helpdesk/videos", "GET /api/helpdesk/limits", "POST /api/helpdesk/refresh", "GET /api/helpdesk/requests/{id:guid}", "DELETE /api/helpdesk/requests/{id:guid}", "GET /api/helpdesk/requests/{id:guid}/captures/{fileid:guid}", "POST /api/helpdesk/requests/{id:guid}/captures/{fileid:guid}/playback", "POST /api/helpdesk/requests/{id:guid}/replies", "POST /api/helpdesk/requests/{id:guid}/joins", "POST /api/helpdesk/requests/{id:guid}/confirmation", "GET /api/helpdesk/settings", "PUT /api/helpdesk/settings"];

    public void ConfigureSettings(IWebHostBuilder builder)
    {
        builder.UseSetting("Helpdesk:Jira:BaseUrl", "https://soporte.example.atlassian.net");
        builder.UseSetting("Helpdesk:Jira:ProjectKey", "SOP");
        builder.UseSetting("Helpdesk:Jira:ProblemIssueTypeId", "10001");
        builder.UseSetting("Helpdesk:Jira:ImprovementIssueTypeId", "10002");
        builder.UseSetting("Helpdesk:Jira:AccountEmail", AccountEmail);
        builder.UseSetting("Helpdesk:Jira:ApiToken", ApiToken);
        builder.UseSetting("Helpdesk:CustomerLabel", "cliente-pruebas");
        builder.UseSetting("Helpdesk:Worker:ProcessInBackground", "false");
    }

    public void EnableBackgroundProcessing(IWebHostBuilder builder) =>
        builder.UseSetting("Helpdesk:Worker:ProcessInBackground", "true");

    public void ConfigureServices(ApiFactory factory, IServiceCollection services) => UseJira(services, new SimulatedJira(factory.Clock, AccountEmail, ApiToken));

    /// <summary>El cliente real de Jira del host habla con <paramref name="jira"/>, que varios hosts pueden compartir.</summary>
    public static void UseJira(IServiceCollection services, SimulatedJira jira) =>
        services.AddHttpClient(HelpdeskInfrastructureRegistration.JiraHttpClientName).ConfigurePrimaryHttpMessageHandler(() => jira);

    /// <summary>La IA del host, para la clasificación del envío (fase 5), es <paramref name="assistant"/>, que varios hosts pueden compartir.</summary>
    public static void UseAssistant(IServiceCollection services, SimulatedAssistant assistant)
    {
        services.RemoveAll<IAssistantOperations>();
        services.AddSingleton<IAssistantOperations>(assistant);
    }
}
