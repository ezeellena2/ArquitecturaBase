using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Lo de Infrastructure del módulo Soporte (ADR 0036): la conexión con Jira sale de la configuración del host
/// (<c>Helpdesk</c>), que carga el despliegue; la valida AddHelpdeskApplication al arrancar. La persistencia se registra
/// siempre, aun con la conexión apagada: los pedidos guardados quedan en la base. El aviso al worker y la versión de la Api
/// son únicos por proceso. El cliente de Jira se registra siempre y nadie lo llama con la conexión apagada.
/// </summary>
public static class HelpdeskInfrastructureRegistration
{
    public const string JiraHttpClientName = "HelpdeskJira";

    public static IServiceCollection AddHelpdeskInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpdeskOptions>().Bind(configuration.GetSection(HelpdeskOptions.SectionName));
        services.AddScoped<IHelpdeskRequestRepository, HelpdeskRequestRepository>();
        services.AddScoped<IHelpdeskRequestReader, HelpdeskRequestReader>();
        services.AddSingleton<IHelpdeskDispatchSignal, HelpdeskDispatchSignal>();
        services.AddSingleton<IHelpdeskAppVersion, HelpdeskAppVersion>();

        // El plazo lo pone cada llamada con su RequestTimeout. Sin loggers (el de encabezados deja el Basic en el estado
        // estructurado), sin resiliencia (un POST repetido crea otro ticket: reintenta el worker) y sin redirecciones.
        services.AddHttpClient<IHelpdeskTicketClient, JiraHelpdeskTicketClient>(JiraHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers().RemoveAllResilienceHandlers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
        return services;
    }
}
