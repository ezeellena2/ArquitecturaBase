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
public sealed class ScheduledJobsSettingsTests(ApiFactory factory)
{
    private const string Route = "/api/settings/jobs";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_installed_job_keeps_its_original_schedule_and_can_be_configured_independently()
    {
        var database = factory.NewDatabaseConnectionString("scheduled_jobs");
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
                var token = (await client.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;
                client.DefaultRequestHeaders.Authorization = new("Bearer", token);
                var initial = await ReadAsync(client);
                var installed = host.Services.GetServices<IHangfireRecurringJob>().ToDictionary(job => job.JobId);
                Assert.NotEmpty(initial.Jobs);
                Assert.Equal(installed.Keys.Order(), initial.Jobs.Select(row => row.Id).Order());
                Assert.All(initial.Jobs, row =>
                {
                    Assert.Equal("Automatic", row.Mode);
                    Assert.Equal(installed[row.Id].CronExpression, row.DefaultCron);
                });

                // El contrato conserva la frecuencia original. Esta base nueva no tiene fuentes de trabajo.
                await WaitForSchedulesAsync(host.Services, jobs => initial.Jobs.All(row => jobs.Any(job =>
                    job.Id == row.Id && (installed[row.Id] is IRecurringJobDemand
                        ? job.Cron == Cron.Never() && job.NextExecution is null
                        : job.Cron == row.DefaultCron))));

                var manual = initial.Jobs.Select(row => new Change(row.Id, "Manual", "Weekly")).ToArray();
                await SaveAsync(client, initial.Revision, manual);
                await WaitForSchedulesAsync(host.Services, jobs => jobs.Count == initial.Jobs.Length && jobs.All(job => job.NextExecution is null));

                var stored = await ReadAsync(client);
                var disabled = stored.Jobs.Select(row => new Change(row.Id, "Disabled", row.Frequency)).ToArray();
                await SaveAsync(client, stored.Revision, disabled);
                await WaitForSchedulesAsync(host.Services, jobs => jobs.Count == 0);
                foreach (var row in stored.Jobs)
                {
                    using var forbidden = await client.PostAsync($"{Route}/{row.Id}/run", null, Ct);
                    Assert.Equal(HttpStatusCode.Conflict, forbidden.StatusCode);
                }

                stored = await ReadAsync(client);
                await SaveAsync(client, stored.Revision,
                    [new("private-file-cleanup", "Automatic", "Weekly"), new("identity-retention", "Manual", "Daily")]);
                await WaitForSchedulesAsync(host.Services, MatchesMixedModes);
            }

            await using var restarted = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("Hangfire:RunServerInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System))));
            using var restartedClient = restarted.CreateClient();
            await WaitForStartupAsync(restarted.Services);
            await WaitForSchedulesAsync(restarted.Services, MatchesMixedModes);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    private static bool MatchesMixedModes(List<RecurringJobDto> jobs) => jobs.Count == 2
        && jobs.Any(job => job.Id == "private-file-cleanup" && job.Cron == "15 3 * * 1" && job.NextExecution.HasValue)
        && jobs.Any(job => job.Id == "identity-retention" && job.NextExecution is null);

    private static async Task<Snapshot> ReadAsync(HttpClient client) => (await client.GetFromJsonAsync<Snapshot>(Route, Ct))!;

    private static async Task SaveAsync(HttpClient client, long revision, Change[] changes)
    {
        using var response = await client.PutAsJsonAsync(Route, new { expectedRevision = revision, changes }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static Task WaitForStartupAsync(IServiceProvider services) =>
        services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single().ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30), Ct);

    private static async Task WaitForSchedulesAsync(IServiceProvider services, Func<List<RecurringJobDto>, bool> predicate)
    {
        var storage = services.GetRequiredService<JobStorage>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            using var connection = storage.GetConnection();
            if (predicate(connection.GetRecurringJobs())) return;
            await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
    }

    private sealed record Change(string Id, string Mode, string Frequency);
    private sealed record Row(string Id, string Mode, string Frequency, string DefaultCron);
    private sealed record Snapshot(long Revision, Row[] Jobs);
}
