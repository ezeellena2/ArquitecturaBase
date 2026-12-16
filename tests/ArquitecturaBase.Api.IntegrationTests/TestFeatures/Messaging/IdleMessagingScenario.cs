using System.Diagnostics;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Testcontainers.PostgreSql;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

internal static class IdleMessagingScenario
{
    internal sealed record Connections(string Role, string ApplicationName, int Minimum, int Peak, int ActivePeak);
    internal sealed record Window(DateTimeOffset StartedUtc, double ElapsedSeconds, int Samples, Connections[] Connections,
        StatementCount[] Statements);

    internal static async Task<Window[]> MeasureAsync(TimeSpan duration, CancellationToken ct)
    {
        await using var factory = CreateFactory();
        await using var observer = await StartAsync(factory, ct);
        var database = ConnectionString(factory, "api1");
        await ApiFactory.CreateSchemaAsync(database, ct);

        await using var first = Host("api1");
        await WarmUpAsync(first, observer, "api1", duration, ct);
        var one = await ObserveAsync(observer, ["api1"], duration, ct, first.Services.GetService<RabbitDispatch>());

        await using var second = Host("api2");
        await WarmUpAsync(second, observer, "api2", duration, ct);
        var two = await ObserveAsync(observer, ["api1", "api2"], duration, ct,
            first.Services.GetService<RabbitDispatch>(), second.Services.GetService<RabbitDispatch>());
        return [one, two];

        WebApplicationFactory<Program> Host(string role) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", ConnectionString(factory, role))
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System)));
            foreach (var module in ApiTestModules.All) module.EnableBackgroundProcessing(builder);
        });
    }

    private static async Task WarmUpAsync(WebApplicationFactory<Program> host, NpgsqlConnection observer, string role,
        TimeSpan duration, CancellationToken ct)
    {
        var services = host.Services;
        await services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!
            .WaitAsync(TimeSpan.FromSeconds(30), ct);
        if (services.GetRequiredService<HangfireRecurringJobRegistrar>().IsIncomplete)
            throw new InvalidOperationException("Hangfire registration failed.");

        if (services.GetService<RabbitDispatch>() is { } listener)
        {
            var calendar = services.GetRequiredService<PassiveHangfireServer>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            while ((await listener.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Healthy ||
                (await calendar.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Healthy)
                await Task.Delay(200, timeout.Token);

            // Señal real de control, fuera de la ventana. El host que mide no tiene por qué ser el líder.
            await using var control = new NpgsqlCommand("""
                SELECT dispatch.enqueue(origin, 'email-delivery', '{}', clock_timestamp(), 0) FROM dispatch.installation
                """, observer);
            var id = (Guid)(await control.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Missing origin."));
            await using var receipt = new NpgsqlCommand("""
                SELECT published_at IS NOT NULL AND completed_at IS NOT NULL AND failure IS NULL
                FROM dispatch.events WHERE id = $1
                """, observer);
            receipt.Parameters.AddWithValue(id);
            while (await receipt.ExecuteScalarAsync(timeout.Token) is not true)
                await Task.Delay(100, timeout.Token);

            // No mezclar una limpieza real con la medición de reposo. No apagar el motor ni cambiar sus cron.
            var next = services.GetRequiredService<HangfireRecurringJobRegistrar>().ReadExecutions()
                .Values.Min(execution => execution.NextExecutionUtc);
            var now = TimeProvider.System.GetUtcNow().UtcDateTime;
            if (next is { } scheduled && scheduled > now && scheduled <= now + duration + TimeSpan.FromSeconds(10))
                await Task.Delay(scheduled - now, ct);
        }

        // Dejar estabilizar el arranque y probar la ruta de medición
        // completa con una consulta vacía a través de cada host, incluso cuando se pide cero descubrimiento.
        await Task.Delay(TimeSpan.FromSeconds(8), ct);
        var before = await StatementDeltas.ReadAsync(observer, ct);
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
            "SELECT id FROM dispatch.events WHERE published_at IS NULL AND false", ct);
        var after = await StatementDeltas.ReadAsync(observer, ct);
        if (!after.Since(before).Any(row => row.Role == role && row.Kind == StatementKind.Dispatch && row.IsDiscovery && row.Rows == 0))
            throw new InvalidOperationException($"No control lookup detected for {role}.");
    }

    private static async Task<Window> ObserveAsync(NpgsqlConnection observer, string[] roles, TimeSpan duration,
        CancellationToken ct, params RabbitDispatch?[] listeners)
    {
        const string sql = """
            SELECT usename, application_name, count(*)::int, count(*) FILTER (WHERE state = 'active')::int
            FROM pg_stat_activity
            WHERE datname = current_database() AND usename IN ('api1', 'api2')
            GROUP BY usename, application_name
            """;
        await using var command = new NpgsqlCommand(sql, observer);
        var connections = roles.ToDictionary(role => role, role => new Connections(role, $"idle-{role}", int.MaxValue, 0, 0));
        var samples = 0;
        var before = await StatementDeltas.ReadAsync(observer, ct);
        var startedUtc = TimeProvider.System.GetUtcNow();
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < duration)
        {
            if (samples % 10 == 0)
            {
                foreach (var listener in listeners)
                    if (listener is not null && (await listener.CheckHealthAsync(new(), ct)).Status != HealthStatus.Healthy)
                        throw new InvalidOperationException("Listener became unhealthy during the idle window.");
            }
            var seen = 0;
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var role = reader.GetString(0);
                    if (!connections.TryGetValue(role, out var host) || host.ApplicationName != reader.GetString(1))
                        throw new InvalidOperationException("Unexpected application name or role.");
                    var total = reader.GetInt32(2);
                    connections[role] = host with
                    {
                        Minimum = Math.Min(host.Minimum, total),
                        Peak = Math.Max(host.Peak, total),
                        ActivePeak = Math.Max(host.ActivePeak, reader.GetInt32(3)),
                    };
                    seen++;
                }
            }
            if (seen != roles.Length) throw new InvalidOperationException("Missing host in pg_stat_activity.");
            samples++;
            var remaining = duration - stopwatch.Elapsed;
            if (remaining > TimeSpan.Zero) await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(900, remaining.TotalMilliseconds)), ct);
        }
        var after = await StatementDeltas.ReadAsync(observer, ct);
        if (roles.Length == 2)
        {
            // La espera de suplencia es continua, pero una misma transacción no debe retener xmin
            // durante la ventana completa (al menos 65 s). Se mide con el reloj de PostgreSQL.
            await using var age = new NpgsqlCommand("""
                SELECT count(*) = 2 AND max(clock_timestamp() - xact_start) < interval '65 seconds'
                FROM pg_stat_activity
                WHERE datname = current_database() AND usename IN ('api1', 'api2')
                    AND wait_event = 'advisory'
                """, observer);
            if (await age.ExecuteScalarAsync(ct) is not true)
                throw new InvalidOperationException("Expected two standby waits with bounded transaction lifetimes.");
        }
        return new Window(startedUtc, stopwatch.Elapsed.TotalSeconds, samples, [.. connections.Values], after.Since(before));
    }

    internal static ApiFactory CreateFactory() => new(new PostgreSqlBuilder("postgres:18.3")
        .WithDatabase("idle")
        .WithPassword(Guid.NewGuid().ToString("N"))
        // Testcontainers apaga las tres por defecto. Conservar el costo de durabilidad en las mediciones.
        .WithCommand("-c", "fsync=on", "-c", "full_page_writes=on", "-c", "synchronous_commit=on")
        .WithCommand("-c", "shared_preload_libraries=pg_stat_statements", "-c", "pg_stat_statements.track=all",
            "-c", "track_io_timing=on")
        .Build());

    internal static async Task<NpgsqlConnection> StartAsync(ApiFactory factory, CancellationToken ct)
    {
        await factory.StartContainersAsync(ct);
        var settings = new NpgsqlConnectionStringBuilder(factory.ConnectionString) { Pooling = false };
        var observer = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await observer.OpenAsync(ct);
            // El secreto es el GUID efímero de este contenedor. Los dos logins heredan los mismos permisos de esquema.
            await using var setup = new NpgsqlCommand($"""
                CREATE EXTENSION pg_stat_statements;
                CREATE ROLE api1 LOGIN PASSWORD '{settings.Password}';
                CREATE ROLE api2 LOGIN PASSWORD '{settings.Password}' IN ROLE api1;
                ALTER DATABASE idle OWNER TO api1
                """, observer);
            await setup.ExecuteNonQueryAsync(ct);
            return observer;
        }
        catch
        {
            await observer.DisposeAsync();
            throw;
        }
    }

    internal static string ConnectionString(ApiFactory factory, string role, bool pooling = true) =>
        new NpgsqlConnectionStringBuilder(factory.ConnectionString)
        {
            Username = role, ApplicationName = $"idle-{role}", Pooling = pooling,
        }.ConnectionString;
}
