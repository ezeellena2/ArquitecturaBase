using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Settings;

[Collection(ApiTestGroup.Name)]
public sealed class PrivateFileCleanupSettingsTests(ApiFactory factory)
{
    private const string Route = "/api/settings/jobs";
    private const string JobId = "private-file-cleanup";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_saved_schedule_survives_a_host_restart_and_disabled_cleanup_cannot_be_triggered()
    {
        var database = factory.NewDatabaseConnectionString("cleanup_settings");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using (var host = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System)))))
            {
                await host.Services.SeedDatabaseAsync(Ct);
                await WaitForStartupAsync(host.Services);
                using var client = host.CreateClient();
                using var anonymous = await client.GetAsync(Route, Ct);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                var token = (await client.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;
                client.DefaultRequestHeaders.Authorization = new("Bearer", token);

                var saved = await ReadAsync(client);
                Assert.Equal("Automatic", saved.Mode);
                Assert.Equal("Original", saved.Frequency);
                using var invalid = await client.PutAsJsonAsync(Route, Body(saved.Revision, "Manual", "Minute"), Ct);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                saved = await UpdateAsync(client, saved, "Automatic", "Daily");
                await WaitForScheduleAsync(host.Services, row => row?.Cron == "15 3 * * *" && row.NextExecution.HasValue);
                saved = await UpdateAsync(client, saved, "Manual", "Daily");
                await WaitForScheduleAsync(host.Services, row => row is not null && !row.NextExecution.HasValue);
                using var trigger = await client.PostAsync($"{Route}/{JobId}/run", null, Ct);
                Assert.Equal(HttpStatusCode.Accepted, trigger.StatusCode);
                saved = await UpdateAsync(client, saved, "Disabled", "Daily");
                await WaitForScheduleAsync(host.Services, row => row is null);
                using var disabled = await client.PostAsync($"{Route}/{JobId}/run", null, Ct);
                Assert.Equal(HttpStatusCode.Conflict, disabled.StatusCode);
                using var stale = await client.PutAsJsonAsync(Route, Body(saved.Revision - 1, "Manual", "Hourly"), Ct);
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            }

            await using var restarted = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System))));
            using var afterRestart = restarted.CreateClient();
            await WaitForStartupAsync(restarted.Services);
            var renewed = (await afterRestart.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;
            afterRestart.DefaultRequestHeaders.Authorization = new("Bearer", renewed);
            var restored = await ReadAsync(afterRestart);
            Assert.Equal("Disabled", restored.Mode);
            Assert.Equal("Daily", restored.Frequency);
            await WaitForScheduleAsync(restarted.Services, row => row is null);
            await UpdateAsync(afterRestart, restored, "Automatic", "Weekly");
            await WaitForScheduleAsync(restarted.Services, row => row?.Cron == "15 3 * * 1" && row.NextExecution.HasValue);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    private static async Task<Schedule> ReadAsync(HttpClient client)
    {
        var settings = (await client.GetFromJsonAsync<Snapshot>(Route, Ct))!;
        var job = settings.Jobs.Single(row => row.Id == JobId);
        return new Schedule(settings.Revision, job.Mode, job.Frequency);
    }

    private static object Body(long revision, string mode, string frequency) =>
        new { expectedRevision = revision, changes = new[] { new { id = JobId, mode, frequency } } };

    private static Task WaitForStartupAsync(IServiceProvider services) =>
        services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30), Ct);

    private static async Task<Schedule> UpdateAsync(HttpClient client, Schedule current, string mode, string frequency)
    {
        using var response = await client.PutAsJsonAsync(Route, Body(current.Revision, mode, frequency), Ct);
        response.EnsureSuccessStatusCode();
        return await ReadAsync(client);
    }

    private static async Task WaitForScheduleAsync(IServiceProvider services, Func<RecurringJobDto?, bool> expected)
    {
        var storage = services.GetRequiredService<JobStorage>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            using var connection = storage.GetConnection();
            var entries = connection.GetRecurringJobs();
            if (entries.Any(row => row.Id == "queued-deliveries-retention") && expected(entries.SingleOrDefault(row => row.Id == JobId))) return;
            await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
        }
    }

    private sealed record Schedule(long Revision, string Mode, string Frequency);
    private sealed record Snapshot(long Revision, Row[] Jobs);
    private sealed record Row(string Id, string Mode, string Frequency);
}
