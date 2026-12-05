using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Lo de Infrastructure del módulo Soporte (ADR 0036): la conexión con Jira sale de la configuración del host
/// (<c>Helpdesk</c>), que carga el despliegue; la valida AddHelpdeskApplication al arrancar. La persistencia se registra
/// siempre, aun con la conexión apagada: los pedidos guardados quedan en la base. El aviso al worker y la versión de la Api
/// son únicos por proceso. El cliente de Jira se registra siempre y nadie lo llama con la conexión apagada. El worker del
/// envío y el chequeo de <c>/health</c> existen sólo con la conexión prendida (<c>Helpdesk:Jira:BaseUrl</c>), como el
/// webhook de WhatsApp, y también los pedidos «Sistema» (fase 6): el proveedor de logs, su cola y su worker.
/// </summary>
public static class HelpdeskInfrastructureRegistration
{
    public const string JiraHttpClientName = "HelpdeskJira";

    public static IServiceCollection AddHelpdeskInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpdeskOptions>().Bind(configuration.GetSection(HelpdeskOptions.SectionName));
        services.AddScoped<IHelpdeskRequestRepository, HelpdeskRequestRepository>();
        services.AddScoped<IHelpdeskRequestReader, HelpdeskRequestReader>();
        services.AddScoped<IHelpdeskClassificationReader, HelpdeskClassificationReader>();
        services.AddScoped<IHelpdeskReplyRepository, HelpdeskReplyRepository>();
        services.AddScoped<IHelpdeskSyncRepository, HelpdeskSyncRepository>();
        services.AddScoped<IHelpdeskSettingsRepository, HelpdeskSettingsRepository>();
        services.AddScoped<IHelpdeskSettingsReader, HelpdeskSettingsReader>();
        services.AddSingleton<HelpdeskDispatchSignal>();
        services.AddSingleton<IHelpdeskDispatchSignal>(provider => provider.GetRequiredService<HelpdeskDispatchSignal>());
        services.AddSingleton<IHelpdeskAppVersion, HelpdeskAppVersion>();

        // El plazo lo pone cada llamada con su RequestTimeout. Sin loggers (el de encabezados deja el Basic en el estado
        // estructurado), sin resiliencia (un POST repetido crea otro ticket: reintenta el worker) y sin redirecciones.
        services.AddHttpClient<IHelpdeskTicketClient, JiraHelpdeskTicketClient>(JiraHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers().RemoveAllResilienceHandlers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) });

        var enabled = configuration.GetSection(HelpdeskOptions.SectionName).GetSection(nameof(HelpdeskOptions.Jira))[nameof(HelpdeskJiraOptions.BaseUrl)];
        if (!string.IsNullOrWhiteSpace(enabled)) AddDispatch(services);
        return services;
    }

    // Uno solo, con su propio tipo: los tests lo llaman con ProcessDueAsync y el host lo corre en segundo plano. La readiness
    // y no la liveness, en Degraded aunque la consulta falle: un Jira caído no saca la Api de servicio ni se arregla reiniciando.
    private static void AddDispatch(IServiceCollection services)
    {
        services.AddOptions<HelpdeskDispatchWorkerOptions>().BindConfiguration(HelpdeskDispatchWorkerOptions.SectionName);
        services.AddSingleton<HelpdeskDispatchBackgroundService>();
        services.AddHostedService(provider => provider.GetRequiredService<HelpdeskDispatchBackgroundService>());
        services.AddSingleton<HelpdeskClosedRequestRetentionBackgroundService>();
        services.AddHostedService(provider => provider.GetRequiredService<HelpdeskClosedRequestRetentionBackgroundService>());
        services.AddHealthChecks().AddCheck<HelpdeskHealthCheck>(HelpdeskHealthCheck.Name, failureStatus: HealthStatus.Degraded);

        // The failures the app logs (fase 6): the LoggerFactory takes every ILoggerProvider of the container.
        services.TryAddSingleton<HelpdeskFailureQueue>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, HelpdeskFailureLoggerProvider>());
        services.AddSingleton<HelpdeskFailureBackgroundService>();
        services.AddHostedService(provider => provider.GetRequiredService<HelpdeskFailureBackgroundService>());
    }
}
