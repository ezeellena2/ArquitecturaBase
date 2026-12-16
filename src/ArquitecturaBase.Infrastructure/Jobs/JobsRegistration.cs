using ArquitecturaBase.Application.Interfaces.Integrations.Jobs;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using Hangfire;
using Hangfire.Common;
using Hangfire.Logging;
using Hangfire.PostgreSql;
using Hangfire.PostgreSql.Factories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Hangfire para los jobs por reloj y su panel (ADR 0039, punto 8, MW6): almacenamiento por contenedor de DI sobre el esquema
/// <c>hangfire</c> (nunca <c>JobStorage.Current</c>, H2), servidor pasivo con RabbitMQ y filtros propios que vencen
/// estados y sanitizan excepciones en <c>hangfire.state</c> (H10).
/// </summary>
internal static class JobsRegistration
{
    internal const string Schema = "hangfire";
    internal static readonly TimeSpan JobExpiration = TimeSpan.FromDays(7);
    internal static readonly TimeSpan InvisibilityTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Cuándo vence un lock de Hangfire que nadie soltó, como el de un proceso que murió (M2).</summary>
    internal static readonly TimeSpan DistributedLockTimeout = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddJobs(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = PersistenceRegistration.GetConnectionString(configuration);

        // Cada host registra su fábrica y entrega a Hangfire el mismo proveedor de logs de proceso.
        // Registrar JobStorage antes de AddHangfire evita recurrir a JobStorage.Current (H2).
        services.AddSingleton<ResilientHangfireLogProvider>();
        services.AddSingleton<ILogProvider>(provider =>
        {
            _ = provider.GetRequiredService<ResilientHangfireLogProvider>();
            return ResilientHangfireLogProvider.Shared;
        });
        services.AddSingleton<JobStorage>(_ =>
        {
            var storageOptions = new PostgreSqlStorageOptions
            {
                SchemaName = Schema,
                QueuePollInterval = TimeSpan.FromMinutes(1),
                PrepareSchemaIfNecessary = true,
                InvisibilityTimeout = InvisibilityTimeout,
                DistributedLockTimeout = DistributedLockTimeout,
            };
            var factory = new NpgsqlConnectionFactory(connectionString, storageOptions);
            return new PassiveJobStorage(factory, storageOptions);
        });

        services.AddHangfire((provider, global) =>
            global.UseLogProvider(provider.GetRequiredService<ILogProvider>()));
        services.Replace(ServiceDescriptor.Singleton<IJobFilterProvider>(provider =>
        {
            _ = provider.GetRequiredService<ILogProvider>();
            return CreateFilterProvider();
        }));

        services.AddSingleton<QueuedDeliveriesRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, QueuedDeliveriesRetentionJob>(
            provider => provider.GetRequiredService<QueuedDeliveriesRetentionJob>()));
        services.AddSingleton<HangfireRecurringJobRegistrar>();
        services.AddSingleton<IScheduledJobsRuntime>(provider => provider.GetRequiredService<HangfireRecurringJobRegistrar>());
        var runServer = configuration.GetValue("Hangfire:RunServerInBackground", true);
        services.AddNotification<ScheduledJobsChanged, ScheduledJobsChangedHandler>("scheduled-jobs-changed", runServer,
            static (handler, message, ct) => handler.HandleAsync(message, ct));

        if (runServer)
        {
            services.AddHostedService<HangfireRecurringJobsStartup>();
            services.AddHealthChecks().AddCheck<HangfireRegistrationHealthCheck>(
                HangfireRegistrationHealthCheck.Name, failureStatus: HealthStatus.Degraded);
            services.AddSingleton<PassiveHangfireServer>();
            services.AddHostedService(provider => provider.GetRequiredService<PassiveHangfireServer>());
            services.AddHealthChecks().AddCheck<PassiveHangfireServer>("hangfire-calendar", failureStatus: HealthStatus.Degraded);
        }

        return services;
    }

    private static JobFilterProviderCollection CreateFilterProvider()
    {
        var filters = new JobFilterCollection();
        filters.Add(new CaptureCultureAttribute());
        filters.Add(new AutomaticRetryAttribute { Attempts = 3 });
        filters.Add(new SanitizedFailedStateFilter());
        // AutomaticRetryAttribute evalúa únicamente FailedState (orden 20). La expiración corre después del reintento.
        filters.Add(new HangfireJobExpirationFilter(JobExpiration) { Order = int.MaxValue });
        return new JobFilterProviderCollection(filters, new JobFilterAttributeFilterProvider());
    }
}
