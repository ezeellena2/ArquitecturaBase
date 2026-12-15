using ArquitecturaBase.Application.Interfaces.Integrations.Jobs;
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
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Hangfire para los jobs por reloj y su panel (ADR 0039, punto 8, MW6): almacenamiento por contenedor de DI sobre el esquema
/// <c>hangfire</c> (nunca <c>JobStorage.Current</c>, H2), servidor mínimo (agenda y cola cada 1 min, un trabajador y latido
/// largo, H9) y filtros propios que vencen estados y sanitizan excepciones en <c>hangfire.state</c> (H10).
/// </summary>
internal static class JobsRegistration
{
    internal const string Schema = "hangfire";
    internal static readonly TimeSpan JobExpiration = TimeSpan.FromDays(7);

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
                InvisibilityTimeout = TimeSpan.FromMinutes(30),
                DistributedLockTimeout = DistributedLockTimeout,
            };
            return new PostgreSqlStorage(new NpgsqlConnectionFactory(connectionString, storageOptions), storageOptions);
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
        services.ConfigureWolverine(options =>
        {
            options.Discovery.IncludeType<ScheduledJobsChangedHandler>();
            options.CodeGeneration.AlwaysUseServiceLocationFor<IScheduledJobsRuntime>();
        });

        if (configuration.GetValue("Hangfire:RunServerInBackground", true))
        {
            services.AddHostedService<HangfireRecurringJobsStartup>();
            services.AddHealthChecks().AddCheck<HangfireRegistrationHealthCheck>(
                HangfireRegistrationHealthCheck.Name, failureStatus: HealthStatus.Degraded);
            services.AddHangfireServer((_, serverOptions) =>
            {
                serverOptions.WorkerCount = 1;
                serverOptions.SchedulePollingInterval = TimeSpan.FromMinutes(1);
                serverOptions.HeartbeatInterval = TimeSpan.FromMinutes(5);
                serverOptions.ServerCheckInterval = TimeSpan.FromMinutes(5);
                serverOptions.ServerTimeout = TimeSpan.FromMinutes(15);
            });
        }

        return services;
    }

    private static JobFilterProviderCollection CreateFilterProvider()
    {
        var filters = new JobFilterCollection();
        filters.Add(new CaptureCultureAttribute());
        filters.Add(new AutomaticRetryAttribute { Attempts = 3 });
        filters.Add(new SanitizedFailedStateFilter());
        filters.Add(new HangfireJobExpirationFilter(JobExpiration));
        return new JobFilterProviderCollection(filters, new JobFilterAttributeFilterProvider());
    }
}
