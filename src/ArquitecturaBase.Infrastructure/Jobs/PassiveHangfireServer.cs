using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Hangfire;
using Hangfire.AspNetCore;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Server;
using Hangfire.States;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// El servidor básico conserva cancelación, panel, latido y vencimiento de estados de Hangfire. Su único proceso
/// de trabajo es éste: espera una señal transaccional de PostgreSQL o el vencimiento concreto que ya conoce.
/// </summary>
internal sealed class PassiveHangfireServer(
    IConfiguration configuration,
    JobStorage storage,
    IJobFilterProvider filters,
    IServiceScopeFactory scopes,
    ITimeZoneResolver zones,
    TimeProvider clock) : IHostedService, IBackgroundProcess, IHealthCheck, IDisposable
{
    private BackgroundProcessingServer? _server;
    private volatile bool _connected;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _server = new BackgroundProcessingServer(storage, new IBackgroundProcess[] { this },
            new Dictionary<string, object> { ["Queues"] = new[] { EnqueuedState.DefaultQueue }, ["WorkerCount"] = 1 },
            new BackgroundProcessingServerOptions
            {
                HeartbeatInterval = TimeSpan.FromMinutes(5),
                ServerCheckInterval = TimeSpan.FromMinutes(5),
                ServerTimeout = TimeSpan.FromMinutes(15),
            });
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_server is null) return;
        _server.SendStop();
        await _server.WaitForShutdownAsync(cancellationToken);
    }

    public void Dispose() => _server?.Dispose();

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(_connected ? HealthCheckResult.Healthy() : HealthCheckResult.Degraded("Hangfire is disconnected."));

    public void Execute(BackgroundProcessContext context)
    {
        try
        {
            ListenAsync(context).GetAwaiter().GetResult();
        }
        finally
        {
            _connected = false;
        }
    }

    private async Task ListenAsync(BackgroundProcessContext context)
    {
        var ct = context.StoppingToken;
        var database = PersistenceRegistration.GetConnectionString(configuration);
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database)
        {
            Pooling = false,
            TcpKeepAlive = true,
        }.ConnectionString);
        await connection.OpenAsync(ct);
        _connected = true;
        // El suplente espera bloqueado. Tomar el liderazgo implica recuperar la agenda y la cola antes de dormir.
        await connection.TakeLeadershipAsync(AdvisoryLockKeys.Calendar, ct);
        await using var prepare = new NpgsqlCommand(WatchStorage, connection);
        await prepare.ExecuteNonQueryAsync(ct);
        var signalled = false;
        connection.Notification += (_, _) => signalled = true;

        var changer = new BackgroundJobStateChanger(filters);
        var worker = new Worker([EnqueuedState.DefaultQueue], new BackgroundJobPerformer(filters, new AspNetCoreJobActivator(scopes)), changer);
        // Execute vuelve tras una sola pasada. El valor 0 en RecurringJobScheduler espera al minuto siguiente.
        var recurring = new RecurringJobScheduler(new BackgroundJobFactory(filters), TimeSpan.FromMilliseconds(1), zones,
            () => clock.GetUtcNow().UtcDateTime);
        var delayed = new DelayedJobScheduler(TimeSpan.Zero, changer);

        while (!context.IsStopping)
        {
            signalled = false;
            var next = await ReadNextAsync(connection, ct);
            var now = clock.GetUtcNow();
            if (next.Recurring <= now)
            {
                recurring.Execute(context);
            }
            else if (next.Delayed <= now)
            {
                delayed.Execute(context);
            }
            else if (next.Queue <= now)
            {
                try
                {
                    worker.Execute(context);
                }
                catch (PassiveJobStorage.JobNoLongerAvailableException)
                {
                    // Cambió la cola entre observar la fila y tomarla. Volver a calcular el vencimiento.
                }
            }
            else
            {
                // Npgsql también despacha notificaciones mientras lee los resultados: no perder la del último commit.
                var due = new[] { next.Queue, next.Recurring, next.Delayed }.Min();
                while (!signalled)
                {
                    var remaining = due - clock.GetUtcNow();
                    if (remaining <= TimeSpan.Zero) break;
                    var wait = remaining is null ? Timeout.Infinite : (int)Math.Min(int.MaxValue, Math.Ceiling(remaining.Value.TotalMilliseconds));
                    await connection.WaitAsync(wait, ct);
                }
            }
        }
    }

    private static async Task<(DateTimeOffset? Queue, DateTimeOffset? Recurring, DateTimeOffset? Delayed)> ReadNextAsync(
        NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT (SELECT min(COALESCE(fetchedat + $1, 'epoch'::timestamptz))
                    FROM hangfire.jobqueue WHERE queue = 'default'),
                   to_timestamp(min(score) FILTER (WHERE key = 'recurring-jobs')),
                   to_timestamp(min(score) FILTER (WHERE key = 'schedule'))
            FROM hangfire.set WHERE key IN ('recurring-jobs', 'schedule') AND score >= 0
            """, connection);
        command.Parameters.AddWithValue(JobsRegistration.InvisibilityTimeout);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        DateTimeOffset? Read(int index) => reader.IsDBNull(index) ? null : reader.GetFieldValue<DateTimeOffset>(index);
        return (Read(0), Read(1), Read(2));
    }

    // El proveedor crea estas tablas al abrir su almacenamiento, después de la migración de negocio.
    private const string WatchStorage = """
        CREATE OR REPLACE FUNCTION hangfire.signal_calendar() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('hangfire_calendar', '');
            RETURN NULL;
        END $$;
        CREATE OR REPLACE TRIGGER calendar_queue_change
            AFTER INSERT OR UPDATE OF fetchedat ON hangfire.jobqueue
            FOR EACH ROW WHEN (NEW.queue = 'default' AND NEW.fetchedat IS NULL)
            EXECUTE FUNCTION hangfire.signal_calendar();
        CREATE OR REPLACE TRIGGER calendar_schedule_change
            AFTER INSERT OR UPDATE OF score ON hangfire.set
            FOR EACH ROW WHEN (NEW.key IN ('recurring-jobs', 'schedule'))
            EXECUTE FUNCTION hangfire.signal_calendar();
        LISTEN hangfire_calendar;
        """;
}
