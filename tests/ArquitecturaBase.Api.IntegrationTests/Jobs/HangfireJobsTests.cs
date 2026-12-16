using System.Diagnostics;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Delivery;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Common;
using Hangfire.Logging;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Jobs;

/// <summary>
/// MW6 (AB-299, ADR 0039): los jobs por reloj registrados en Hangfire no llevan datos personales en sus argumentos, son
/// idempotentes al correr dos veces seguidas, purgan <c>QueuedDeliveries</c> vencidos (H12), sanitizan las excepciones de
/// terceros en <c>hangfire.state</c> con vencimiento configurado (H10) y aíslan el almacenamiento por contenedor de DI entre
/// dos <see cref="ApiFactory"/> en paralelo sin tocar <see cref="JobStorage.Current"/> (H2).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HangfireJobsTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_recurring_job_is_registered_without_personal_data_and_runs_idempotently_twice()
    {
        var registrar = factory.Services.GetRequiredService<HangfireRecurringJobRegistrar>();
        var storage = factory.Services.GetRequiredService<JobStorage>();

        await registrar.RegisterAllAsync(Ct);

        // Con todos los módulos instalados hay 10 jobs por reloj (3 del núcleo + 7 de módulos opcionales).
        Assert.True(registrar.Jobs.Count >= 3);

        List<RecurringJobDto> stored;
        using (var connection = storage.GetConnection())
        {
            stored = connection.GetRecurringJobs();
        }

        foreach (var declared in registrar.Jobs)
        {
            var entry = Assert.Single(stored, candidate => candidate.Id == declared.JobId);
            Assert.False(entry.Removed);
            Assert.NotNull(entry.Job);
            Assert.Equal("UTC", entry.TimeZoneId);
            var expectedCron = declared.CronExpression;
            if (declared is IRecurringJobDemand demand)
            {
                // La base compartida puede tener fuentes de otras pruebas. Sin trabajo para el próximo
                // minuto, el registro conserva la ejecución manual sin despertar periódicamente.
                var current = factory.Clock.GetUtcNow().UtcDateTime;
                var nextMinute = current.Date.AddHours(current.Hour).AddMinutes(current.Minute + 1);
                var due = await demand.FindNextUtcAsync(current, Ct);
                if (due is null || due > nextMinute)
                {
                    expectedCron = Cron.Never();
                    Assert.Null(entry.NextExecution);
                }
            }

            Assert.Equal(expectedCron, entry.Cron);

            // H10: ningún job devuelve Task<T> ni lleva cadenas, correos, teléfonos o ids en sus argumentos.
            Assert.Equal(typeof(Task), entry.Job!.Method.ReturnType);
            var arg = Assert.Single(entry.Job.Args);
            Assert.IsType<CancellationToken>(arg);
        }

        // H12: una fila vencida de QueuedDeliveries se purga con el job por reloj, y una vigente queda intacta.
        var expiredChannel = "mw6-expired-" + Guid.NewGuid().ToString("N");
        var activeChannel = "mw6-active-" + Guid.NewGuid().ToString("N");
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        await factory.ExecuteScopeAsync(provider => provider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            var store = provider.GetRequiredService<DurableMessageStore>();
            Assert.True(await store.TryEnqueueAsync(expiredChannel, 2, "test", "expired-secret", now.AddSeconds(1), token));
            Assert.True(await store.TryEnqueueAsync(activeChannel, 2, "test", "active-secret", now.AddHours(1), token));
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct));

        factory.Clock.Advance(TimeSpan.FromSeconds(5));

        try
        {
            foreach (var declared in registrar.Jobs)
            {
                await declared.RunAsync(Ct);
                await declared.RunAsync(Ct);
            }

            Assert.False(await factory.ExecuteDbContextAsync(
                db => db.Set<QueuedDelivery>().AnyAsync(row => row.Channel == expiredChannel, Ct)));
            Assert.True(await factory.ExecuteDbContextAsync(
                db => db.Set<QueuedDelivery>().AnyAsync(row => row.Channel == activeChannel, Ct)));
        }
        finally
        {
            await factory.ExecuteDbContextAsync(async db =>
            {
                var remaining = await db.Set<QueuedDelivery>()
                    .Where(row => row.Channel == expiredChannel || row.Channel == activeChannel)
                    .ToListAsync(Ct);
                db.RemoveRange(remaining);
                await db.SaveChangesAsync(Ct);
            });
        }
    }

    [Fact]
    public async Task Third_party_exceptions_are_sanitized_in_hangfire_state_and_expire()
    {
        var isolatedDb = factory.NewDatabaseConnectionString("hf_state");
        await ApiFactory.CreateSchemaAsync(isolatedDb, Ct);

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", isolatedDb)
            .UseSetting("Hangfire:RunServerInBackground", "true"));
        _ = host.Services;

        var client = host.Services.GetRequiredService<IBackgroundJobClient>();
        var rawJobId = client.Enqueue(() => FailingThirdPartyProbe.ThrowRawAsync(CancellationToken.None));
        var runnerJobId = client.Enqueue(() => FailingThirdPartyProbe.ThrowViaRunnerAsync(CancellationToken.None));
        var okJobId = client.Enqueue(() => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None));

        var rawData = await WaitForStateDataAsync(isolatedDb, rawJobId, "Failed");
        var runnerData = await WaitForStateDataAsync(isolatedDb, runnerJobId, "Failed");
        var rawExpireAt = await WaitForExpireAtAsync(isolatedDb, rawJobId, "Failed");
        var runnerExpireAt = await WaitForExpireAtAsync(isolatedDb, runnerJobId, "Failed");
        var okExpireAt = await WaitForExpireAtAsync(isolatedDb, okJobId, "Succeeded");

        foreach (var data in new[] { rawData, runnerData })
        {
            Assert.Contains(nameof(SanitizedJobException), data, StringComparison.Ordinal);
            Assert.Contains(nameof(HttpRequestException), data, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-bearer-token-999", data, StringComparison.Ordinal);
            Assert.DoesNotContain("cliente.privado@ejemplo.com", data, StringComparison.Ordinal);
        }

        // El filtro por contenedor de DI fija JobExpirationTimeout en 7 días tanto en Succeeded como en Failed (H10).
        var minExpiry = TimeProvider.System.GetUtcNow().UtcDateTime.AddDays(6);
        foreach (var expireAt in new[] { okExpireAt, rawExpireAt, runnerExpireAt })
        {
            Assert.NotNull(expireAt);
            Assert.True(expireAt!.Value > minExpiry);
        }

        Assert.Equal(2, host.Services.GetRequiredService<JobStorage>().GetMonitoringApi().FailedCount());
    }

    [Fact]
    public async Task RegisterAll_removes_stale_recurring_jobs_that_are_no_longer_registered_in_DI()
    {
        var registrar = factory.Services.GetRequiredService<HangfireRecurringJobRegistrar>();
        var manager = factory.Services.GetRequiredService<IRecurringJobManager>();
        var storage = factory.Services.GetRequiredService<JobStorage>();
        const string staleJobId = "obsolete-module-recurring-job";

        manager.AddOrUpdate<QueuedDeliveriesRetentionJob>(
            staleJobId,
            job => job.RunAsync(CancellationToken.None),
            "0 * * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

        await registrar.RegisterAllAsync(Ct);

        using var connection = storage.GetConnection();
        var ids = connection.GetRecurringJobs().Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(staleJobId, ids);
        foreach (var declared in registrar.Jobs)
        {
            Assert.Contains(declared.JobId, ids);
        }
    }

    [Fact]
    public async Task Two_ApiFactories_in_parallel_do_not_overwrite_each_others_Hangfire_storage()
    {
        await using var secondFactory = new ApiFactory();
        await secondFactory.InitializeAsync();

        var firstManager = factory.Services.GetRequiredService<IRecurringJobManager>();
        var secondManager = secondFactory.Services.GetRequiredService<IRecurringJobManager>();
        var firstStorage = factory.Services.GetRequiredService<JobStorage>();
        var secondStorage = secondFactory.Services.GetRequiredService<JobStorage>();

        Assert.NotSame(firstStorage, secondStorage);

        // H2: ningún host inicializa ni lee JobStorage.Current.
        Assert.Throws<InvalidOperationException>(() => _ = JobStorage.Current);

        const string firstOnlyId = "parallel-first-only";
        const string secondOnlyId = "parallel-second-only";

        firstManager.AddOrUpdate<QueuedDeliveriesRetentionJob>(
            firstOnlyId,
            job => job.RunAsync(CancellationToken.None),
            "0 * * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        secondManager.AddOrUpdate<QueuedDeliveriesRetentionJob>(
            secondOnlyId,
            job => job.RunAsync(CancellationToken.None),
            "0 * * * *",
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

        try
        {
            using var firstConnection = firstStorage.GetConnection();
            using var secondConnection = secondStorage.GetConnection();

            var firstIds = firstConnection.GetRecurringJobs().Select(job => job.Id).ToHashSet(StringComparer.Ordinal);
            var secondIds = secondConnection.GetRecurringJobs().Select(job => job.Id).ToHashSet(StringComparer.Ordinal);

            Assert.Contains(firstOnlyId, firstIds);
            Assert.DoesNotContain(secondOnlyId, firstIds);

            Assert.Contains(secondOnlyId, secondIds);
            Assert.DoesNotContain(firstOnlyId, secondIds);

            Assert.Throws<InvalidOperationException>(() => _ = JobStorage.Current);
        }
        finally
        {
            firstManager.RemoveIfExists(firstOnlyId);
            secondManager.RemoveIfExists(secondOnlyId);
        }
    }

    private static async Task<string> WaitForStateDataAsync(string connectionString, string jobId, string stateName)
    {
        var id = long.Parse(jobId, System.Globalization.CultureInfo.InvariantCulture);
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand(
                """
                SELECT s.data::text
                FROM hangfire.state s
                WHERE s.jobid = @id AND s.name = @state
                ORDER BY s.id DESC
                LIMIT 1;
                """,
                connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("state", stateName);
            if (await command.ExecuteScalarAsync(Ct) is string data)
            {
                return data;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        throw new TimeoutException($"Hangfire job {jobId} did not enter {stateName} state within 15 seconds.");
    }

    private static async Task<DateTime?> WaitForExpireAtAsync(string connectionString, string jobId, string stateName)
    {
        var id = long.Parse(jobId, System.Globalization.CultureInfo.InvariantCulture);
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand(
                """
                SELECT j.expireat
                FROM hangfire.job j
                WHERE j.id = @id AND j.statename = @state
                LIMIT 1;
                """,
                connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("state", stateName);
            await using var reader = await command.ExecuteReaderAsync(Ct);
            if (await reader.ReadAsync(Ct))
            {
                return reader.IsDBNull(0) ? null : reader.GetDateTime(0);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        throw new TimeoutException($"Hangfire job {jobId} did not enter {stateName} state within 15 seconds.");
    }

    public static class FailingThirdPartyProbe
    {
        [AutomaticRetry(Attempts = 0)]
        public static Task ThrowRawAsync(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            throw new HttpRequestException("POST https://api.proveedor.test failed: Bearer secret-bearer-token-999 for cliente.privado@ejemplo.com");
        }

        [AutomaticRetry(Attempts = 0)]
        public static Task ThrowViaRunnerAsync(CancellationToken cancellationToken) =>
            HangfireJobRunner.RunAsync(
                "probe-job",
                _ => throw new HttpRequestException("Bearer secret-bearer-token-999 cliente.privado@ejemplo.com"),
                onFailure: null,
                cancellationToken);

        public static Task SucceedAsync(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// Prueba el <see cref="LogProvider"/> estático de proceso de Hangfire: corre en <see cref="AloneTestGroup"/> para que ningún otro
/// host paralelo empuje su fábrica encima durante la aserción.
/// </summary>
[Collection(AloneTestGroup.Name)]
public sealed class HangfireLogSurvivalTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Disposing_a_temporary_host_does_not_silence_Hangfire_logs_on_surviving_hosts()
    {
        const string category = "Hangfire.SurvivingHostProbe";
        var marker = "surviving-host-probe-" + Guid.NewGuid().ToString("N");
        var captureA = new HangfireLogCapture();
        await using var hostA = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Logging:LogLevel:Hangfire", "Information")
            .ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(captureA)));
        _ = hostA.Services.GetRequiredService<IJobFilterProvider>();

        var log = LogProvider.GetLogger(category);
        log.Info(marker + "-before");
        Assert.Contains(marker + "-before", captureA.Messages);

        var captureB = new HangfireLogCapture();
        var barrier = new HostDisposalBarrier();
        await using var hostB = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Logging:LogLevel:Hangfire", "Information")
            .ConfigureTestServices(services =>
            {
                services.AddSingleton<ILoggerProvider>(captureB);
                services.AddSingleton<IHostedService>(_ => barrier);
            }));
        var cancellationToken = TestContext.Current.CancellationToken;
        var disposal = Task.CompletedTask;
        try
        {
            _ = hostB.Services.GetRequiredService<IJobFilterProvider>();
            var lifetime = hostB.Services.GetRequiredService<IHostApplicationLifetime>();
            log.Info(marker + "-during");
            Assert.Contains(marker + "-during", captureB.Messages);
            Assert.DoesNotContain(marker + "-during", captureA.Messages);

            disposal = Task.Run(() => hostB.DisposeAsync().AsTask(), cancellationToken);
            // El host ya se detuvo, pero la barrera mantiene su contenedor en plena disposición.
            await barrier.Entered.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            Assert.True(lifetime.ApplicationStopped.IsCancellationRequested);

            var after = marker + "-after";
            log.Info(after);
            LogProvider.GetLogger(category).Info(after);
            Assert.DoesNotContain(after, captureB.Messages);
            Assert.Equal(2, captureA.Messages.Count(message => message == after));
        }
        finally
        {
            barrier.Release();
            await disposal;
        }
    }

    private sealed class HostDisposalBarrier : IHostedService, IAsyncDisposable
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Release() => _release.TrySetResult();

        public ValueTask DisposeAsync()
        {
            _entered.TrySetResult();
            return new ValueTask(_release.Task);
        }
    }

    private sealed class HangfireLogCapture : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class Logger(HangfireLogCapture owner, string categoryName) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) =>
                logLevel >= Microsoft.Extensions.Logging.LogLevel.Information
                && (categoryName == "Hangfire" || categoryName.StartsWith("Hangfire.", StringComparison.Ordinal));

            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    owner.Messages.Enqueue(formatter(state, exception));
                }
            }
        }
    }
}
