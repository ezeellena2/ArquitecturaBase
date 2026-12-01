using ArquitecturaBase.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La Api de los tests corre con Soporte prendido, contra un sitio de Jira inventado: ningún test llama a Jira. Los que
/// lo apagan o lo dejan a medias lo hacen con WithWebHostBuilder. Lleva el inventario de las rutas del módulo.
/// </summary>
internal sealed class HelpdeskTestModule : IApiTestModule
{
    public const string ApiToken = "helpdesk-test-token";

    public IReadOnlyCollection<string> Routes => ["GET /api/helpdesk/requests", "POST /api/helpdesk/requests", "GET /api/helpdesk/limits"];

    public void ConfigureSettings(IWebHostBuilder builder)
    {
        builder.UseSetting("Helpdesk:Jira:BaseUrl", "https://soporte.example.atlassian.net");
        builder.UseSetting("Helpdesk:Jira:ProjectKey", "SOP");
        builder.UseSetting("Helpdesk:Jira:ProblemIssueTypeId", "10001");
        builder.UseSetting("Helpdesk:Jira:ImprovementIssueTypeId", "10002");
        builder.UseSetting("Helpdesk:Jira:AccountEmail", "soporte@example.com");
        builder.UseSetting("Helpdesk:Jira:ApiToken", ApiToken);
        builder.UseSetting("Helpdesk:CustomerLabel", "cliente-pruebas");
    }

    public void ConfigureServices(ApiFactory factory, IServiceCollection services)
    {
    }
}
