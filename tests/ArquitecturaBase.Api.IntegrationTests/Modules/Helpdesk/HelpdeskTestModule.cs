using System.Globalization;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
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

    // R8: Configuración › Soporte se lee de Redis.
    public IReadOnlyCollection<string> CachedSingletonTables => ["HelpdeskSettings"];

    // R4: un pedido abierto que no tuvo actividad en el último día y cuya consulta por hora ya se hizo hace diez minutos. Una
    // ronda programada cada dos minutos sin mirar la actividad (la regresión de M1) volvería a llamar a Jira.
    public async Task PrepareQuietAsync(IServiceProvider services, ApiFactory factory, CancellationToken cancellationToken)
    {
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "Quieto " + key, "Sin novedades.", Guid.CreateVersion7(),
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], factory.Clock.GetUtcNow().UtcDateTime).Value;
        if (request.RecordTicket(key).IsFailure || request.MarkReceived().IsFailure)
        {
            throw new InvalidOperationException("The quiet request could not be prepared.");
        }

        await using (var scope = services.CreateAsyncScope())
        {
            var saved = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
                return Task.FromResult(Result.Success());
            }, CommitPolicy.OnSuccess, cancellationToken);
            if (saved.IsFailure)
            {
                throw new InvalidOperationException("The quiet request could not be saved.");
            }
        }

        factory.Clock.Advance(HelpdeskSync.ActivityWindow + HelpdeskSync.IdleQueryInterval);
        await RunQuietRoundAsync(services, cancellationToken);
        factory.Clock.Advance(TimeSpan.FromMinutes(10));
    }

    // Lo que hace el job de Jira en un tic: pedir la ronda programada y, si quedó pedida, correrla como la cola.
    public async Task RunQuietRoundAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IHelpdeskSyncQueueService>().RequestScheduledAsync(cancellationToken);
        }

        await using var round = services.CreateAsyncScope();
        var status = await round.ServiceProvider.GetRequiredService<IHelpdeskSyncReader>().FindStatusAsync(cancellationToken);
        if (status.PendingRequestId is { } messageId)
        {
            await round.ServiceProvider.GetRequiredService<IHelpdeskSyncRoundService>()
                .RunAsync(new HelpdeskSyncPending(messageId, null, null), cancellationToken);
        }
    }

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
