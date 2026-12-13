using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskHangfireRegistrationTests(ApiFactory factory)
{
    [Fact]
    public async Task Disabling_and_reenabling_the_module_removes_and_restores_its_recurring_jobs()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = factory.NewDatabaseConnectionString("hf_module");
        await ApiFactory.CreateSchemaAsync(database, ct);

        // The hosts run the Hangfire server and the Helpdesk worker: the database goes at the end, with the connections it keeps.
        try
        {
            foreach (var moduleEnabled in new[] { true, false, true })
            {
                await using var api = factory.WithWebHostBuilder(builder => builder
                    .UseSetting("ConnectionStrings:appdb", database)
                    .UseSetting("Modules:Helpdesk:Enabled", moduleEnabled ? "true" : "false")
                    .UseSetting("Helpdesk:Worker:ProcessInBackground", "true")
                    .UseSetting("Hangfire:RunServerInBackground", "true")
                    // The registration retries a transient failure after a delay on the host clock. Nothing here advances the
                    // shared fake one, so after such a failure the wait below would never end.
                    .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System))));
                var services = api.Services;
                var startup = services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single();
                await startup.ExecuteTask!.WaitAsync(ct);

                var expected = services.GetServices<IHangfireRecurringJob>().Select(job => job.JobId).Order(StringComparer.Ordinal);
                using var connection = services.GetRequiredService<JobStorage>().GetConnection();
                var stored = connection.GetRecurringJobs().Select(job => job.Id).Order(StringComparer.Ordinal).ToArray();
                Assert.Equal(expected, stored);
                Assert.Equal(moduleEnabled, stored.Contains("helpdesk-jira-sync", StringComparer.Ordinal));
                Assert.Equal(moduleEnabled, stored.Contains("helpdesk-closed-request-retention", StringComparer.Ordinal));
            }
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }
}
