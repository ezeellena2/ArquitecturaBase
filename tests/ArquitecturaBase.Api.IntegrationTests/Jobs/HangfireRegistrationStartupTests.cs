using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Common;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Jobs;

[Collection(ApiTestGroup.Name)]
public sealed class HangfireRegistrationStartupTests(ApiFactory factory)
{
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_incomplete_registration_is_logged_without_raw_exception_details(bool transient)
    {
        const string rawDetail = "synthetic-connection-secret";
        var clock = new RetryClock();
        var capture = new FakeLogger<HangfireRecurringJobRegistrar>();
        var storage = new UnavailableStorage(() => transient
            ? new NpgsqlException(rawDetail, new TimeoutException(rawDetail))
            : new InvalidOperationException(rawDetail));
        using var host = CreateRegistrationHost(storage, factory.Services.GetRequiredService<IRecurringJobManager>(),
            factory.Services.GetServices<IHangfireRecurringJob>(), clock, capture);
        await host.StartAsync(Ct);
        var registration = RegistrationTask(host);

        if (transient)
        {
            foreach (var seconds in new[] { 5, 15, 30, 60 })
            {
                var delay = await WaitForRetryAsync(clock, registration);
                Assert.Equal(TimeSpan.FromSeconds(seconds), delay);
                clock.Advance(delay);
            }
        }

        var unexpectedRetry = clock.NextRetryAsync(Ct).AsTask();
        Assert.Same(registration, await Task.WhenAny(registration, unexpectedRetry));
        await registration.WaitAsync(Ct);
        Assert.Equal(transient ? 5 : 1, storage.ConnectionAttempts);
        var logs = capture.Collector.GetSnapshot();
        Assert.Equal(transient ? 4 : 0, logs.Count(record => record.Level == LogLevel.Warning));
        var failure = Assert.Single(logs, record => record.Level == LogLevel.Error);
        Assert.Contains("registration remains incomplete", failure.Message, StringComparison.Ordinal);
        Assert.Contains(transient ? nameof(NpgsqlException) : nameof(InvalidOperationException),
            failure.Message, StringComparison.Ordinal);
        Assert.All(logs, record =>
        {
            Assert.Null(record.Exception);
            Assert.DoesNotContain(rawDetail, record.Message, StringComparison.Ordinal);
        });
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

        builder.Services.AddSingleton<HangfireRecurringJobRegistrar>();
        builder.Services.AddHostedService<HangfireRecurringJobsStartup>();
        return builder.Build();
    }

    private static Task RegistrationTask(IHost host) =>
        host.Services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!;

    private static async Task<TimeSpan> WaitForRetryAsync(RetryClock clock, Task registration)
    {
        var retry = clock.NextRetryAsync(Ct).AsTask();
        Assert.Same(retry, await Task.WhenAny(registration, retry));
        return await retry;
    }

    private static string[] SortedIds(IEnumerable<IHangfireRecurringJob> jobs) =>
        jobs.Select(job => job.JobId).Order(StringComparer.Ordinal).ToArray();

    private static string[] StoredIds(JobStorage storage)
    {
        using var connection = storage.GetConnection();
        return connection.GetRecurringJobs().Select(job => job.Id).Order(StringComparer.Ordinal).ToArray();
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
