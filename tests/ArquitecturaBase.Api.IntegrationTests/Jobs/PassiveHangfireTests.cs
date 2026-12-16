using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Server;
using Hangfire.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using static ArquitecturaBase.Api.IntegrationTests.Jobs.HangfireJobsTests;

namespace ArquitecturaBase.Api.IntegrationTests.Jobs;

[Collection(ApiTestGroup.Name)]
public sealed class PassiveHangfireTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manual_trigger_and_a_future_job_survive_handover_without_an_idle_fetch_loop()
    {
        var db = factory.NewDatabaseConnectionString("hf_events");
        await ApiFactory.CreateSchemaAsync(db, Ct);
        try
        {
            await using var writer = Jobs(db, consume: false);
            var client = writer.GetRequiredService<IBackgroundJobClient>();
            var manager = writer.GetRequiredService<IRecurringJobManager>();
            manager.AddOrUpdate("probe", () => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None),
                Cron.Never(), new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
            var storage = writer.GetRequiredService<JobStorage>();
            var first = client.Enqueue(() => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None));

            await using var listener = Jobs(db, consume: true);
            await using var next = Jobs(db, consume: true);
            var server = Server(listener);
            var replacement = Server(next);
            await server.StartAsync(Ct);
            try
            {
                await WaitForStateAsync(storage, first, "Succeeded");
                await replacement.StartAsync(Ct);
                manager.Trigger("probe");
                using var connection = storage.GetConnection();
                var triggered = Assert.Single(connection.GetRecurringJobs()).LastJobId;
                Assert.NotNull(triggered);
                await WaitForStateAsync(storage, triggered, "Succeeded");
            }
            finally
            {
                await server.StopAsync(Ct);
            }

            var due = client.Schedule(() => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None), TimeSpan.FromSeconds(3));
            try
            {
                await WaitForStateAsync(storage, due, "Succeeded");
                var failed = client.Enqueue(() => FailingThirdPartyProbe.ThrowRawAsync(CancellationToken.None));
                await WaitForStateAsync(storage, failed, "Failed");
                Assert.Equal(1, storage.GetMonitoringApi().FailedCount());
                foreach (var state in storage.GetMonitoringApi().JobDetails(failed).History)
                {
                    var persisted = state.Reason + string.Join(" ", state.Data.Values);
                    Assert.DoesNotContain("secret-bearer-token-999", persisted, StringComparison.Ordinal);
                    Assert.DoesNotContain("cliente.privado@ejemplo.com", persisted, StringComparison.Ordinal);
                }
                await using var observer = new NpgsqlConnection(db);
                await observer.OpenAsync(Ct);
                await using var command = new NpgsqlCommand("""
                    SELECT count(*) FROM pg_trigger WHERE tgname IN ('calendar_queue_change', 'calendar_schedule_change')
                    """, observer);
                Assert.Equal(2L, await command.ExecuteScalarAsync(Ct));
            }
            finally
            {
                await replacement.StopAsync(Ct);
            }

            using var safety = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            safety.CancelAfter(TimeSpan.FromSeconds(10));
            using var empty = storage.GetConnection();
            Assert.Throws<PassiveJobStorage.JobNoLongerAvailableException>(() =>
                empty.FetchNextJob(["default"], safety.Token));
            Assert.False(safety.IsCancellationRequested);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }

    [Fact]
    public async Task A_calendar_change_interrupts_an_empty_wait_and_retries_run_at_their_deadline()
    {
        var db = factory.NewDatabaseConnectionString("hf_cron");
        await ApiFactory.CreateSchemaAsync(db, Ct);
        try
        {
            await using var listener = Jobs(db, consume: true);
            var server = Server(listener);
            var client = listener.GetRequiredService<IBackgroundJobClient>();
            var manager = listener.GetRequiredService<IRecurringJobManager>();
            var storage = listener.GetRequiredService<JobStorage>();
            await server.StartAsync(Ct);
            try
            {
                var first = client.Enqueue(() => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None));
                await WaitForStateAsync(storage, first, "Succeeded");
                manager.AddOrUpdate("cron", () => FailingThirdPartyProbe.SucceedAsync(CancellationToken.None),
                    "*/2 * * * * *", new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
                using var connection = storage.GetConnection();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                string? recurring;
                while ((recurring = Assert.Single(connection.GetRecurringJobs()).LastJobId) is null)
                    await Task.Delay(50, timeout.Token);
                await WaitForStateAsync(storage, recurring, "Succeeded");
                manager.RemoveIfExists("cron");

                var retry = client.Enqueue(() => RetryProbe.FailOnce(null!));
                await WaitForStateAsync(storage, retry, "Succeeded");
                var history = storage.GetMonitoringApi().JobDetails(retry).History;
                Assert.Contains(history, state => state.StateName == "Scheduled");
                foreach (var state in history)
                    Assert.DoesNotContain("Temporary failure.", state.Reason + string.Join(" ", state.Data.Values), StringComparison.Ordinal);
            }
            finally
            {
                await server.StopAsync(Ct);
            }
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }

    public static class RetryProbe
    {
        [AutomaticRetry(Attempts = 1, DelaysInSeconds = new[] { 2 })]
        public static void FailOnce(PerformContext context)
        {
            if (context.GetJobParameter<int>("RetryCount") == 0)
                throw new HttpRequestException("Temporary failure.");
        }
    }

    private ServiceProvider Jobs(string db, bool consume)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:appdb"] = db,
            ["Hangfire:RunServerInBackground"] = consume ? "true" : "false",
        }).Build();
        return new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System)
            .AddSingleton(factory.Services.GetRequiredService<IHostApplicationLifetime>())
            .AddSingleton<IConfiguration>(configuration).AddJobs(configuration).BuildServiceProvider();
    }

    private static IHostedService Server(IServiceProvider provider) =>
        Assert.Single(provider.GetServices<IHostedService>(), service => service is IBackgroundProcess);

    private static async Task WaitForStateAsync(JobStorage storage, string id, string expected)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var connection = storage.GetConnection();
        while (connection.GetStateData(id)?.Name != expected)
            await Task.Delay(50, timeout.Token);
    }
}
