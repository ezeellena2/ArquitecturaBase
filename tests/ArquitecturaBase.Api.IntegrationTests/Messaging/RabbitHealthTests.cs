using System.Collections.Concurrent;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Messaging;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

[Collection(AloneTestGroup.Name)]
public sealed class RabbitHealthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_colocated_broker_must_be_ready_before_the_new_revision_can_receive_traffic()
    {
        var database = factory.NewDatabaseConnectionString("cold_broker");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("ConnectionStrings:rabbitmq", "amqp://127.0.0.1:1")
                .UseSetting("Messaging:LocalBroker", "true"));
            var checks = host.Services.GetRequiredService<HealthCheckService>();
            Assert.Equal(HealthStatus.Unhealthy, (await checks.CheckHealthAsync(c => c.Name == "rabbitmq", Ct)).Status);
            Assert.Equal(HealthStatus.Healthy, (await checks.CheckHealthAsync(c => c.Tags.Contains("live"), Ct)).Status);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Quarantine_degrades_readiness_without_degrading_liveness()
    {
        var database = factory.NewDatabaseConnectionString("health");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
            await using var replica = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
            var checks = host.Services.GetRequiredService<HealthCheckService>();
            var listener = host.Services.GetRequiredService<RabbitDispatch>();
            var second = replica.Services.GetRequiredService<RabbitDispatch>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            while ((await listener.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Healthy ||
                   (await second.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Healthy)
                await Task.Delay(100, timeout.Token);
            await using var connection = new NpgsqlConnection(database);
            await connection.OpenAsync(Ct);
            await using var quarantine = new NpgsqlCommand("SELECT dispatch.reject(gen_random_uuid(),'unknown')", connection);
            await quarantine.ExecuteNonQueryAsync(Ct);
            while ((await listener.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Degraded ||
                   (await second.CheckHealthAsync(new(), timeout.Token)).Status != HealthStatus.Degraded)
                await Task.Delay(100, timeout.Token);
            var live = await checks.CheckHealthAsync(check => check.Tags.Contains("live"), Ct);
            Assert.DoesNotContain("rabbitmq", live.Entries.Keys);
            Assert.Equal(HealthStatus.Healthy, live.Status);
            var ready = await checks.CheckHealthAsync(check => check.Name == "rabbitmq", Ct);
            Assert.Equal(HealthStatus.Degraded, ready.Status);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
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
                .UseSetting("Logging:LogLevel:RabbitMQ", "Information")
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
            || category == "RabbitMQ"
            || category.StartsWith("RabbitMQ.", StringComparison.Ordinal)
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
}
