using System.Collections.Concurrent;
using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Messaging;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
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
/// Azure), una vuelta ociosa emite cero líneas de log, también la de cada job por reloj cuando llega su hora (AB-328).
/// </summary>
[Collection(AloneTestGroup.Name)]
public sealed class WolverineHealthTests(ApiFactory factory) : IClassFixture<ApiFactory>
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

        // 3. Si el almacenamiento de mensajería falla, el check devuelve Degraded sin tumbar /health, registra un Warning
        //    sanitizado sólo con el tipo de excepción (sin cadena de conexión ni secretos) y usa ventana corta de fallo (5 s)
        //    para recuperarse rápido sin esperar los 60 s de resultados sanos.
        var warningCapture = new WarningLogCapture();
        var brokenConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:appdb"] = "Host=127.0.0.1;Port=1;Database=missing;Username=none;Password=secret-db-pass-777;Timeout=1",
            })
            .Build();
        var brokenServices = new ServiceCollection();
        brokenServices.AddSingleton<IConfiguration>(brokenConfig);
        brokenServices.AddSingleton<TimeProvider>(clock);
        brokenServices.AddLogging(logging => logging.AddProvider(warningCapture));
        brokenServices.AddMessaging(brokenConfig);
        await using var brokenProvider = brokenServices.BuildServiceProvider();
        var broken = brokenProvider.GetRequiredService<WolverineHealthCheck>();

        var brokenResult = await broken.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(HealthStatus.Degraded, brokenResult.Status);
        Assert.Equal(1, broken.Queries);

        var warning = Assert.Single(warningCapture.Entries);
        Assert.DoesNotContain("secret-db-pass-777", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", warning, StringComparison.Ordinal);

        // Dentro de los 5 s del cacheo negativo no repite consulta; pasados 6 s vuelve a consultar.
        clock.Advance(TimeSpan.FromSeconds(2));
        _ = await broken.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(1, broken.Queries);

        clock.Advance(TimeSpan.FromSeconds(4));
        _ = await broken.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(2, broken.Queries);
    }

    [Fact]
    public async Task Idle_background_rounds_and_every_cron_emit_zero_information_log_lines()
    {
        var isolatedDb = factory.NewDatabaseConnectionString("mw7_idle");
        await ApiFactory.CreateSchemaAsync(isolatedDb, Ct);
        var capture = new IdleLogCapture();

        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder
                .UseSetting("ConnectionStrings:appdb", isolatedDb)
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .UseSetting("Email:ProcessInBackground", "true")
                .UseSetting("Logging:LogLevel:Default", "Information")
                .UseSetting("Logging:LogLevel:ArquitecturaBase", "Information")
                .UseSetting("Logging:LogLevel:Wolverine", "Information")
                .UseSetting("Logging:LogLevel:Hangfire", "Information")
                .ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(capture));

            foreach (var module in ApiTestModules.All)
            {
                module.EnableBackgroundProcessing(builder);
            }
        });

        // Arranca el host, espera el registro de los jobs por reloj y deja pasar los barridos únicos de *Startup.
        var storage = host.Services.GetRequiredService<JobStorage>();
        var jobIds = host.Services.GetServices<IHangfireRecurringJob>().Select(job => job.JobId).Order(StringComparer.Ordinal).ToArray();
        await UntilAsync(() => RecurringJobIds(storage).SequenceEqual(jobIds), TimeSpan.FromSeconds(30),
            () => "Registered: " + string.Join(", ", RecurringJobIds(storage)));
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        capture.StartRecording();
        var quietUntil = TimeProvider.System.GetUtcNow() + TimeSpan.FromSeconds(65);

        // AB-328: el reloj de Hangfire llega a la hora de cada job. El servidor corre una vuelta de cada uno sin nada que hacer,
        // como cuando cae su cron, y esa vuelta ociosa tampoco escribe en Information.
        var manager = (IRecurringJobManagerV2)host.Services.GetRequiredService<IRecurringJobManager>();
        var runs = jobIds.ToDictionary(id => id, manager.TriggerJob, StringComparer.Ordinal);
        await UntilAsync(() => runs.Values.All(run => StateOf(storage, run) == SucceededState.StateName), TimeSpan.FromMinutes(3),
            () => "States: " + string.Join(", ", runs.Select(run => $"{run.Key}={StateOf(storage, run.Value)}")));

        // Más de los 30 s de ScheduledJobPollingTime de Wolverine y de los 60 s de QueuePollInterval/SchedulePollingInterval
        // de Hangfire: cero líneas Information o superiores.
        var rest = quietUntil - TimeProvider.System.GetUtcNow();
        if (rest > TimeSpan.Zero)
        {
            await Task.Delay(rest, Ct);
        }

        Assert.Empty(capture.Entries);
    }

    private static string[] RecurringJobIds(JobStorage storage)
    {
        using var connection = storage.GetConnection();
        return connection.GetRecurringJobs().Select(job => job.Id).Order(StringComparer.Ordinal).ToArray();
    }

    private static string? StateOf(JobStorage storage, string backgroundJobId)
    {
        using var connection = storage.GetConnection();
        return connection.GetJobData(backgroundJobId)?.State;
    }

    private static async Task UntilAsync(Func<bool> condition, TimeSpan timeout, Func<string> describe)
    {
        var deadline = TimeProvider.System.GetUtcNow() + timeout;
        while (!condition())
        {
            Assert.True(TimeProvider.System.GetUtcNow() < deadline, $"Timed out after {timeout}. {describe()}");
            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        }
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
            category == "ArquitecturaBase"
            || category.StartsWith("ArquitecturaBase.", StringComparison.Ordinal)
            || category == "Wolverine"
            || category.StartsWith("Wolverine.", StringComparison.Ordinal)
            || category == "Hangfire"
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

    private sealed class WarningLogCapture : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(WarningLogCapture owner, string categoryName) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) =>
                logLevel >= LogLevel.Warning
                && categoryName == typeof(WolverineHealthCheck).FullName;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    owner.Entries.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}
