using System.Collections.Concurrent;
using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

/// <summary>
/// MW7 (AB-300, ADR 0039): <c>/health</c> informa <c>Healthy</c> sin mensajes en <c>wolverine.wolverine_dead_letters</c> y pasa
/// a <c>Degraded</c> con un mensaje ahí o si el almacenamiento de mensajería falla, sin degradar <c>/alive</c> y cacheando la
/// consulta 60 s (H14). Además, en reposo con <c>Information</c> prendido (incluidos los cuatro despachadores del parche de
/// Azure), una vuelta ociosa emite cero líneas de log.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WolverineHealthTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Readiness_is_healthy_until_dead_letters_appear_or_storage_fails_without_degrading_liveness_or_querying_per_request()
    {
        var isolatedDb = factory.NewDatabaseConnectionString("mw7_health");
        await ApiFactory.CreateSchemaAsync(isolatedDb, Ct);
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", isolatedDb)
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            }));
        using var client = host.CreateClient();
        var check = host.Services.GetRequiredService<WolverineHealthCheck>();

        // 1. Sin mensajes en la cola de errores -> Healthy, y seis pedidos separados 10 s (como el probe de Azure) hacen una sola consulta SQL.
        for (var probe = 0; probe < 6; probe++)
        {
            using var response = await client.GetAsync("/health", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Ct));
            if (probe < 5)
            {
                clock.Advance(TimeSpan.FromSeconds(10));
            }
        }

        Assert.Equal(1, check.Queries);

        // 2. Entra un mensaje a wolverine_dead_letters: dentro de los 60 s sigue el valor cacheado; cumplidos los 60 s pasa a Degraded
        //    mientras /alive sigue Healthy.
        await InsertDeadLetterAsync(isolatedDb);

        using (var stillCached = await client.GetAsync("/health", Ct))
        {
            Assert.Equal("Healthy", await stillCached.Content.ReadAsStringAsync(Ct));
            Assert.Equal(1, check.Queries);
        }

        clock.Advance(TimeSpan.FromSeconds(15));
        using (var degraded = await client.GetAsync("/health", Ct))
        using (var alive = await client.GetAsync("/alive", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, degraded.StatusCode);
            Assert.Equal("Degraded", await degraded.Content.ReadAsStringAsync(Ct));
            Assert.Equal(2, check.Queries);

            Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
            Assert.Equal("Healthy", await alive.Content.ReadAsStringAsync(Ct));
        }

        var healthService = host.Services.GetRequiredService<HealthCheckService>();
        var liveReport = await healthService.CheckHealthAsync(registration => registration.Tags.Contains("live"), Ct);
        Assert.DoesNotContain(WolverineHealthCheck.Name, liveReport.Entries.Keys);

        // 3. Si el almacenamiento de mensajería falla, el check devuelve Degraded y nunca lanza ni tumba /health.
        var broken = new WolverineHealthCheck("Host=127.0.0.1;Port=1;Database=missing;Username=none;Password=none;Timeout=1", clock);
        var brokenResult = await broken.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(HealthStatus.Degraded, brokenResult.Status);
    }

    [Fact]
    public async Task Idle_background_rounds_emit_zero_information_log_lines()
    {
        var isolatedDb = factory.NewDatabaseConnectionString("mw7_idle");
        await ApiFactory.CreateSchemaAsync(isolatedDb, Ct);
        var capture = new IdleLogCapture();

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", isolatedDb)
            .UseSetting("Hangfire:RunServerInBackground", "true")
            .UseSetting("Email:ProcessInBackground", "true")
            .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
            .UseSetting("WhatsApp:ProcessInboundInBackground", "true")
            .UseSetting("WhatsApp:ProcessOutgoingInBackground", "true")
            .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "true")
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true")
            .UseSetting("Helpdesk:Worker:ProcessInBackground", "true")
            .UseSetting("Arca:Invoicing:Worker:ProcessInBackground", "true")
            .UseSetting("Logging:LogLevel:Default", "Information")
            .UseSetting("Logging:LogLevel:ArquitecturaBase", "Information")
            .UseSetting("Logging:LogLevel:Wolverine", "Information")
            .UseSetting("Logging:LogLevel:Hangfire", "Information")
            .ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(capture)));

        // Arranca el host y deja pasar los barridos únicos de *Startup.
        _ = host.Services;
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        capture.StartRecording();

        // Más de los 30 s de ScheduledJobPollingTime de Wolverine, en completo reposo: cero líneas Information o superiores.
        await Task.Delay(TimeSpan.FromSeconds(33), Ct);

        Assert.Empty(capture.Entries);
    }

    private static async Task InsertDeadLetterAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO wolverine.wolverine_dead_letters (id, execution_time, body, message_type, received_at, source, exception_type, exception_message, sent_at, replayable)
            VALUES (@id, NOW(), @body, 'test.message', 'local://test', 'mw7-test', 'SanitizedException', 'Test failure', NOW(), false);
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("body", new byte[] { 1, 2, 3 });
        await command.ExecuteNonQueryAsync(Ct);
    }

    private sealed class IdleLogCapture : ILoggerProvider
    {
        private volatile bool _recording;

        public ConcurrentQueue<string> Entries { get; } = new();

        public void StartRecording()
        {
            while (Entries.TryDequeue(out _))
            {
            }

            _recording = true;
        }

        public ILogger CreateLogger(string categoryName) => new CategoryLogger(this, categoryName);

        public void Dispose()
        {
        }

        private static bool IsTrackedCategory(string category) =>
            category.StartsWith("ArquitecturaBase.", StringComparison.Ordinal)
            || category.StartsWith("Wolverine.", StringComparison.Ordinal)
            || category.StartsWith("Hangfire.", StringComparison.Ordinal);

        private sealed class CategoryLogger(IdleLogCapture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!owner._recording || logLevel < LogLevel.Information || !IsTrackedCategory(category))
                {
                    return;
                }

                owner.Entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)}");
            }
        }
    }
}
