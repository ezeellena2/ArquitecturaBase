using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Caching;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Messaging;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// Lo de Infrastructure del módulo Soporte (ADR 0036, ADR 0039): la conexión con Jira sale de la configuración del host
/// (<c>Helpdesk</c>), que carga el despliegue; la valida AddHelpdeskApplication al arrancar. La persistencia se registra
/// siempre, aun con la conexión apagada: los pedidos guardados quedan en la base. La versión de la Api es única por proceso.
/// El cliente de Jira se registra siempre y nadie lo llama con la conexión apagada. El despacho por RabbitMQ y el chequeo de
/// <c>/health</c> existen sólo con la conexión prendida (<c>Helpdesk:Jira:BaseUrl</c>), como el webhook de WhatsApp, y también
/// los pedidos «Sistema» (fase 6): el proveedor de logs, su cola y su lector en memoria.
/// </summary>
public static class HelpdeskInfrastructureRegistration
{
    public const string JiraHttpClientName = "HelpdeskJira";
    internal const string DispatchQueue = "helpdesk-dispatches";
    internal const string SyncQueue = "helpdesk-sync";

    public static IServiceCollection AddHelpdeskInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpdeskOptions>().Bind(configuration.GetSection(HelpdeskOptions.SectionName));
        services.AddScoped<IHelpdeskRequestRepository, HelpdeskRequestRepository>();
        services.AddScoped<HelpdeskRequestReader>();
        services.AddScoped<IHelpdeskRequestReader>(provider => provider.GetRequiredService<HelpdeskRequestReader>());
        services.AddScoped<IHelpdeskDispatchQueueReader>(provider => provider.GetRequiredService<HelpdeskRequestReader>());
        services.AddScoped<IHelpdeskClassificationReader, HelpdeskClassificationReader>();
        services.AddScoped<IHelpdeskReplyRepository, HelpdeskReplyRepository>();
        services.AddScoped<IHelpdeskSyncRepository, HelpdeskSyncRepository>();
        services.AddScoped<IHelpdeskSyncReader, HelpdeskSyncReader>();
        services.AddSingleton(new ScheduleInput(typeof(HelpdeskRequest)));
        services.AddSingleton(new ScheduleInput(typeof(HelpdeskSettings)));
        services.AddSingleton(new ScheduleInput(typeof(HelpdeskSync)));
        services.AddScoped<IHelpdeskSettingsRepository, HelpdeskSettingsRepository>();
        services.AddScoped<IHelpdeskSettingsReader, HelpdeskSettingsReader>();
        services.AddSingleton<IHelpdeskSettingsCache, HelpdeskSettingsCache>();
        services.AddSingleton<IHelpdeskAppVersion, HelpdeskAppVersion>();

        // El plazo lo pone cada llamada con su RequestTimeout. Sin loggers (el de encabezados deja el Basic en el estado
        // estructurado), sin resiliencia (un POST repetido crea otro ticket: reintenta el despacho) y sin redirecciones.
        services.AddHttpClient<JiraHelpdeskTicketClient>(JiraHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers().RemoveAllResilienceHandlers()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
        services.AddTransient<IHelpdeskTicketClient>(provider => provider.GetRequiredService<JiraHelpdeskTicketClient>());
        services.AddSingleton<JiraClassificationOptionsCache>();

        var enabled = configuration.GetSection(HelpdeskOptions.SectionName).GetSection(nameof(HelpdeskOptions.Jira))[nameof(HelpdeskJiraOptions.BaseUrl)];
        AddDispatchQueue(services, configuration, !string.IsNullOrWhiteSpace(enabled));
        if (!string.IsNullOrWhiteSpace(enabled))
        {
            AddDispatch(services, configuration);
        }
        else
        {
            services.AddSingleton<IHelpdeskDispatchProcessor, DisabledHelpdeskDispatchProcessor>();
        }

        return services;
    }

    private static void AddDispatch(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpdeskDispatchWorkerOptions>().BindConfiguration(HelpdeskDispatchWorkerOptions.SectionName);
        services.AddSingleton<HelpdeskDispatchProcessor>();
        services.AddSingleton<IHelpdeskDispatchProcessor>(provider => provider.GetRequiredService<HelpdeskDispatchProcessor>());
        services.AddSingleton<HelpdeskClosedRequestRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, HelpdeskClosedRequestRetentionJob>(
            provider => provider.GetRequiredService<HelpdeskClosedRequestRetentionJob>()));
        services.AddHealthChecks().AddCheck<HelpdeskHealthCheck>(HelpdeskHealthCheck.Name, failureStatus: HealthStatus.Degraded);

        // The failures the app logs (fase 6): the LoggerFactory takes every ILoggerProvider of the container.
        services.TryAddSingleton<HelpdeskFailureQueue>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, HelpdeskFailureLoggerProvider>());
        services.AddSingleton<HelpdeskFailureBackgroundService>();
        services.AddHostedService(provider => provider.GetRequiredService<HelpdeskFailureBackgroundService>());
    }

    private static void AddDispatchQueue(IServiceCollection services, IConfiguration configuration, bool enabled)
    {
        var consume = enabled && configuration.GetValue("Helpdesk:Worker:ProcessInBackground", true);
        services.AddDispatch<HelpdeskDispatchesPending, HelpdeskDispatchesPendingHandler>(DispatchQueue, consume,
            static (handler, message, ct) => handler.HandleAsync(message, ct), continuation: static _ => new HelpdeskDispatchesPending());
        services.AddNotification<HelpdeskSyncPending, HelpdeskSyncPendingHandler>(SyncQueue, consume,
            static (handler, message, ct) => handler.HandleAsync(message, ct));
        if (!consume)
        {
            return;
        }

        services.AddHostedService<HelpdeskDispatchStartup>();
        services.AddSingleton<HelpdeskJiraSyncJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, HelpdeskJiraSyncJob>(
            provider => provider.GetRequiredService<HelpdeskJiraSyncJob>()));
    }
}
