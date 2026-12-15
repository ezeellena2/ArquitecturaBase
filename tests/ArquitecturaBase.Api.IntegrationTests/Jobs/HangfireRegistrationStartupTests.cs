using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Jobs;

[Collection(ApiTestGroup.Name)]
public sealed class HangfireRegistrationStartupTests(ApiFactory factory)
{
    private static readonly TimeSpan LockTimeout = JobsRegistration.DistributedLockTimeout;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_partial_registration_is_repaired_without_duplicate_jobs()
    {
        var database = factory.NewDatabaseConnectionString("hf_registration");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        var clock = new RetryClock();
        await using var api = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
        var storage = api.Services.GetRequiredService<JobStorage>();
        var allJobs = api.Services.GetServices<IHangfireRecurringJob>().ToArray();
        Assert.Empty(StoredIds(storage));
        var probe = new FailingManager(api.Services.GetRequiredService<IRecurringJobManager>(),
            addCall => addCall == 2 ? new TimeoutException("synthetic connection timeout") : null);
        using var host = CreateRegistrationHost(storage, probe, allJobs, clock);
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);
        var retry = clock.NextRetryAsync(Ct).AsTask();
        if (await Task.WhenAny(registration, retry) == retry)
        {
            Assert.Equal(allJobs[0].JobId, Assert.Single(StoredIds(storage)));
            clock.Advance(await retry);
        }

        await registration.WaitAsync(Ct);
        Assert.Equal(SortedIds(allJobs), StoredIds(storage));
        var callsAfterSuccess = probe.AddCalls;
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(callsAfterSuccess, probe.AddCalls);
        Assert.False(clock.HasPendingRetries);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task A_lock_left_by_a_stopped_process_is_retried_once_it_expires_and_every_recurring_job_ends_registered()
    {
        var database = factory.NewDatabaseConnectionString("hf_stale_lock");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        var clock = new RetryClock();
        await using var api = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
        var storage = api.Services.GetRequiredService<JobStorage>();
        var allJobs = api.Services.GetServices<IHangfireRecurringJob>().ToArray();
        Assert.Empty(StoredIds(storage));

        // The previous process died holding the lock of the first job: Hangfire keeps the row until DistributedLockTimeout.
        // Hangfire.PostgreSql names the lock of a recurring job with its schema in front.
        var resource = $"{JobsRegistration.Schema}:lock:recurring-job:{allJobs[0].JobId}";
        await ExecuteSqlAsync(database, "INSERT INTO hangfire.lock (resource, updatecount, acquired) VALUES (@resource, 1, now())", resource);
        using var host = CreateRegistrationHost(storage, api.Services.GetRequiredService<IRecurringJobManager>(), allJobs, clock);
        var health = Health(host);

        // Until every job is registered, readiness says so: before the first attempt and while it waits for the lock.
        Assert.Equal(HealthStatus.Degraded, await health());
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);
        Assert.Equal(HealthStatus.Degraded, await health());

        // Hangfire waits 15 s for the lock and gives up. Retrying before the lock expires would fail again; meanwhile /health says so.
        var delay = await WaitForRetryAsync(clock, registration);
        Assert.True(delay >= LockTimeout, $"The registrar retried after {delay}, before the stale lock expires ({LockTimeout}).");
        Assert.Empty(StoredIds(storage));
        Assert.Equal(HealthStatus.Degraded, await health());

        // The stale row ages while the registrar waits; then Hangfire drops it and one attempt registers every job.
        await ExecuteSqlAsync(database,
            "UPDATE hangfire.lock SET acquired = acquired - make_interval(secs => @seconds) WHERE resource = @resource",
            resource, delay.TotalSeconds);
        clock.Advance(delay);
        await registration.WaitAsync(Ct);

        Assert.Equal(SortedIds(allJobs), StoredIds(storage));
        Assert.False(clock.HasPendingRetries);
        Assert.Equal(HealthStatus.Healthy, await health());
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Readiness_waits_for_the_registration_only_where_the_server_registers_the_jobs()
    {
        // Without the Hangfire server, the default of the tests, nothing registers the jobs at startup: readiness does not wait.
        Assert.DoesNotContain(factory.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations,
            entry => entry.Name == HangfireRegistrationHealthCheck.Name);

        var database = factory.NewDatabaseConnectionString("hf_readiness");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using var api = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System))));

            // In /health (readiness) and never in /alive: a restart does not release a lock that did not expire.
            var check = api.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
                .Single(entry => entry.Name == HangfireRegistrationHealthCheck.Name);
            Assert.Equal(HealthStatus.Degraded, check.FailureStatus);
            Assert.DoesNotContain("live", check.Tags);

            await api.Services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!.WaitAsync(Ct);
            var report = await api.Services.GetRequiredService<HealthCheckService>()
                .CheckHealthAsync(entry => entry.Name == HangfireRegistrationHealthCheck.Name, Ct);
            Assert.Equal(HealthStatus.Healthy, report.Status);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Stopping_the_host_cancels_the_retry_wait()
    {
        var clock = new RetryClock();
        var capture = new FakeLogger<HangfireRecurringJobRegistrar>();
        var storage = new UnavailableStorage(() => new TimeoutException("synthetic connection timeout"));
        using var host = CreateRegistrationHost(storage, factory.Services.GetRequiredService<IRecurringJobManager>(),
            factory.Services.GetServices<IHangfireRecurringJob>(), clock, capture);
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);
        await WaitForRetryAsync(clock, registration);

        await host.StopAsync(Ct);
        await registration.WaitAsync(Ct);
        clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, storage.ConnectionAttempts);
        Assert.False(clock.HasPendingRetries);
        Assert.DoesNotContain(capture.Collector.GetSnapshot(), record => record.Level == LogLevel.Error);
    }

    [Fact]
    public async Task A_transient_failure_keeps_retrying_each_lock_timeout_without_giving_up_or_raw_exception_details()
    {
        const string rawDetail = "synthetic-connection-secret";
        var clock = new RetryClock();
        var capture = new FakeLogger<HangfireRecurringJobRegistrar>();
        var storage = new UnavailableStorage(() => new NpgsqlException(rawDetail, new TimeoutException(rawDetail)));
        using var host = CreateRegistrationHost(storage, factory.Services.GetRequiredService<IRecurringJobManager>(),
            factory.Services.GetServices<IHangfireRecurringJob>(), clock, capture);
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);

        // The short waits cover a blip of the database; past them it keeps trying, never sooner than a lock left behind expires.
        foreach (var expected in new[] { 5, 15, 30, 60 }.Select(seconds => TimeSpan.FromSeconds(seconds)).Append(LockTimeout).Append(LockTimeout))
        {
            var delay = await WaitForRetryAsync(clock, registration);
            Assert.Equal(expected, delay);
            clock.Advance(delay);
        }

        await WaitForRetryAsync(clock, registration);
        Assert.Equal(7, storage.ConnectionAttempts);
        Assert.Equal(HealthStatus.Degraded, await Health(host)());
        await host.StopAsync(Ct);
        await registration.WaitAsync(Ct);

        var logs = capture.Collector.GetSnapshot();
        Assert.Equal(7, logs.Count(record => record.Level == LogLevel.Warning));
        Assert.DoesNotContain(logs, record => record.Level >= LogLevel.Error);
        Assert.All(logs, record =>
        {
            Assert.Null(record.Exception);
            Assert.DoesNotContain(rawDetail, record.Message, StringComparison.Ordinal);
            Assert.Contains(nameof(NpgsqlException), record.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_permanent_failure_stops_with_one_error_without_raw_exception_details()
    {
        const string rawDetail = "synthetic-connection-secret";
        var clock = new RetryClock();
        var capture = new FakeLogger<HangfireRecurringJobRegistrar>();
        var storage = new UnavailableStorage(() => new InvalidOperationException(rawDetail));
        using var host = CreateRegistrationHost(storage, factory.Services.GetRequiredService<IRecurringJobManager>(),
            factory.Services.GetServices<IHangfireRecurringJob>(), clock, capture);
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);

        var unexpectedRetry = clock.NextRetryAsync(Ct).AsTask();
        Assert.Same(registration, await Task.WhenAny(registration, unexpectedRetry));
        await registration.WaitAsync(Ct);
        Assert.Equal(1, storage.ConnectionAttempts);
        var logs = capture.Collector.GetSnapshot();
        var failure = Assert.Single(logs);
        Assert.Equal(LogLevel.Error, failure.Level);
        Assert.Contains("registration remains incomplete", failure.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.Exception);
        Assert.DoesNotContain(rawDetail, failure.Message, StringComparison.Ordinal);
        Assert.Equal(HealthStatus.Degraded, await Health(host)());
        await host.StopAsync(Ct);
    }

    private static IHost CreateRegistrationHost(
        JobStorage storage,
        IRecurringJobManager manager,
        IEnumerable<IHangfireRecurringJob> jobs,
        TimeProvider clock,
        ILogger<HangfireRecurringJobRegistrar>? logger = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(storage);
        builder.Services.AddSingleton(manager);
        builder.Services.AddSingleton(jobs);
        builder.Services.AddSingleton(clock);
        if (logger is not null)
        {
            builder.Services.AddSingleton(logger);
        }

        builder.Services.AddSingleton<ISystemSettingsRepository, EmptySettingsRepository>();
        builder.Services.AddSingleton<HangfireRecurringJobRegistrar>();
        builder.Services.AddHostedService<HangfireRecurringJobsStartup>();
        return builder.Build();
    }

    private static Func<Task<HealthStatus>> Health(IHost host)
    {
        var check = new HangfireRegistrationHealthCheck(host.Services.GetRequiredService<HangfireRecurringJobRegistrar>());
        return async () => (await check.CheckHealthAsync(new HealthCheckContext(), Ct)).Status;
    }

    private static Task RegistrationTask(IHost host) =>
        host.Services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!;

    private static async Task<TimeSpan> WaitForRetryAsync(RetryClock clock, Task registration)
    {
        var retry = clock.NextRetryAsync(Ct).AsTask();
        Assert.Same(retry, await Task.WhenAny(registration, retry));
        return await retry;
    }

    private static async Task ExecuteSqlAsync(string connectionString, string sql, string resource, double? seconds = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("resource", resource);
        if (seconds is { } value)
        {
            command.Parameters.AddWithValue("seconds", value);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    private static string[] SortedIds(IEnumerable<IHangfireRecurringJob> jobs) =>
        jobs.Select(job => job.JobId).Order(StringComparer.Ordinal).ToArray();

    private static string[] StoredIds(JobStorage storage)
    {
        using var connection = storage.GetConnection();
        return connection.GetRecurringJobs().Select(job => job.Id).Order(StringComparer.Ordinal).ToArray();
    }

    private sealed class EmptySettingsRepository : ISystemSettingsRepository
    {
        public Task<SystemSettings?> GetAsync(CancellationToken cancellationToken) => Task.FromResult<SystemSettings?>(null);
        public Task LockAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Add(SystemSettings settings) => throw new NotSupportedException();
    }

    private sealed class FailingManager(IRecurringJobManager inner, Func<int, Exception?> failure) : IRecurringJobManager
    {
        public int AddCalls { get; private set; }

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            if (failure(++AddCalls) is { } exception)
            {
                throw exception;
            }

            inner.AddOrUpdate(recurringJobId, job, cronExpression, options);
        }

        public void Trigger(string recurringJobId) => inner.Trigger(recurringJobId);

        public void RemoveIfExists(string recurringJobId) => inner.RemoveIfExists(recurringJobId);
    }

    private sealed class UnavailableStorage(Func<Exception> failure) : JobStorage
    {
        public int ConnectionAttempts { get; private set; }

        public override IStorageConnection GetConnection()
        {
            ConnectionAttempts++;
            throw failure();
        }

        public override IMonitoringApi GetMonitoringApi() => throw new NotSupportedException();
    }

    private sealed class RetryClock : TimeProvider
    {
        private readonly FakeTimeProvider _clock = new();
        private readonly Channel<TimeSpan> _retries = Channel.CreateUnbounded<TimeSpan>();

        public bool HasPendingRetries => _retries.Reader.TryPeek(out _);

        public void Advance(TimeSpan elapsed) => _clock.Advance(elapsed);

        public ValueTask<TimeSpan> NextRetryAsync(CancellationToken cancellationToken) =>
            _retries.Reader.ReadAsync(cancellationToken);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _clock.CreateTimer(callback, state, dueTime, period);
            _retries.Writer.TryWrite(dueTime);
            return timer;
        }
    }
}
