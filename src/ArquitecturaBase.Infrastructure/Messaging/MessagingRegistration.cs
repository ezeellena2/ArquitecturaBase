using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using JasperFx.CodeGeneration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.Runtime;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// Wolverine para lo que se prende solo (ADR 0039): modo Solo, porque cada instalación tiene una réplica; colas locales
/// durables, que procesan en el acto después del commit; y la revisión de lo programado y de lo que quedó a medias cada
/// 30 s. Sin descubrimiento por convención: cada handler se suma con <c>ConfigureWolverine</c> desde el registro de su área.
/// </summary>
internal static class MessagingRegistration
{
    internal const string Schema = "wolverine";

    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration,
        Func<string?, bool>? belongsToDisabledModule = null)
    {
        var connectionString = PersistenceRegistration.GetConnectionString(configuration);

        services.AddWolverine(options =>
        {
            options.Durability.Mode = DurabilityMode.Solo;
            options.Durability.ScheduledJobPollingTime = TimeSpan.FromSeconds(30);

            // Viene prendido y consulta la base para contar mensajes: sin eso, en reposo sólo queda la revisión de 30 s.
            options.Durability.DurabilityMetricsEnabled = false;

            // La cola de errores guarda el texto de la excepción en claro: no queda para siempre (el plazo de Wolverine).
            options.Durability.DeadLetterQueueExpirationEnabled = true;

            // ADR 0039, punto 5: un reintento corto en memoria, después programados, y agotados, la cola de errores. Lo esperable
            // (lo incierto, la vigencia, lo que espera otra versión) lo resuelve el servicio sin lanzar: esto es lo imprevisto.
            options.OnAnyException()
                .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1))
                .Then.ScheduleRetry(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30))
                .Then.MoveToErrorQueue();

            // M4 (H10): una sola guarda para todas las cadenas, también las que se sumen. Antes de los reintentos, el log y la cola
            // de errores, cualquier falla de un handler sigue con su tipo y sin el texto ni la pila de un tercero.
            options.Policies.AddMiddleware(typeof(SanitizedMessageFailures), _ => true);

            options.PersistMessagesWithPostgresql(connectionString, Schema);
            options.Policies.UseDurableLocalQueues();
            options.Policies.MessageExecutionLogLevel(LogLevel.None);
            options.Policies.MessageSuccessLogLevel(LogLevel.None);
            options.Discovery.DisableConventionalDiscovery();

            // En memoria al arrancar: Auto escribe el código generado en la carpeta de la Api, y Static lo pide en el
            // repositorio, donde nombraría a todos los módulos (ADR 0039, enmienda del 2026-12-07).
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Dynamic;
        });

        // Una sola instancia por scope: la publica el caso de uso y la guarda, libera o descarta la unidad de trabajo.
        services.AddScoped<MessageOutbox>();
        services.AddScoped<IMessageOutbox>(serviceProvider => serviceProvider.GetRequiredService<MessageOutbox>());

        if (belongsToDisabledModule is not null)
        {
            // ADR 0040 (AB-345): lo de un módulo apagado se estaciona sin costo en reposo, y el arranque con el módulo prendido lo suelta.
            services.AddSingleton<IMissingHandler>(new DisabledModuleMessageDeferral(belongsToDisabledModule));
            services.AddSingleton(provider => new DisabledModuleMessageRelease(
                () => provider.GetRequiredService<IWolverineRuntime>().Storage.ScheduledMessages,
                () => provider.GetRequiredService<IWolverineRuntime>().Options.ServiceName,
                belongsToDisabledModule,
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<ILogger<DisabledModuleMessageRelease>>()));
            services.AddHostedService<DisabledModuleMessagesStartup>();
            services.AddHealthChecks().AddCheck<DisabledModuleMessagesHealthCheck>(
                DisabledModuleMessagesHealthCheck.Name, failureStatus: HealthStatus.Degraded);
        }

        // MW7 (ADR 0039, H14): avisa en /health si la cola de errores tiene algo o si la mensajería falla, sin tocar /alive.
        services.AddSingleton(serviceProvider => new WolverineHealthCheck(
            PersistenceRegistration.GetConnectionString(serviceProvider.GetRequiredService<IConfiguration>()),
            serviceProvider.GetRequiredService<TimeProvider>(),
            serviceProvider.GetRequiredService<ILogger<WolverineHealthCheck>>()));
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            WolverineHealthCheck.Name,
            serviceProvider => serviceProvider.GetRequiredService<WolverineHealthCheck>(),
            HealthStatus.Degraded,
            tags: null));

        return services;
    }
}
