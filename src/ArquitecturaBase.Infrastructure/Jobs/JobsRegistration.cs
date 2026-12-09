using ArquitecturaBase.Infrastructure.Persistence;
using Hangfire;
using Hangfire.Common;
using Hangfire.Logging;
using Hangfire.PostgreSql;
using Hangfire.PostgreSql.Factories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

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

    public static IServiceCollection AddJobs(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = PersistenceRegistration.GetConnectionString(configuration);

        // Antes de AddHangfire: así TryAddSingletonChecked<JobStorage> e ILogProvider conservan las instancias del contenedor y
        // nunca tocan JobStorage.Current ni dejan un LoggerFactory dispuesto en el proveedor estático de Hangfire (H2).
        services.AddSingleton<ResilientHangfireLogProvider>(
            provider => new ResilientHangfireLogProvider(provider.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<ILogProvider>(
            provider => provider.GetRequiredService<ResilientHangfireLogProvider>());
        services.AddSingleton<JobStorage>(_ =>
        {
            var storageOptions = new PostgreSqlStorageOptions
            {
                SchemaName = Schema,
                QueuePollInterval = TimeSpan.FromMinutes(1),
                PrepareSchemaIfNecessary = true,
                InvisibilityTimeout = TimeSpan.FromMinutes(30),
                DistributedLockTimeout = TimeSpan.FromMinutes(5),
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

        if (configuration.GetValue("Hangfire:RunServerInBackground", true))
        {
            services.AddHostedService<HangfireRecurringJobsStartup>();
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
