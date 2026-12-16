using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class RabbitCalendarTests(ApiFactory factory)
{
    [Fact]
    public async Task Without_any_configured_feed_the_catalog_job_stays_manual_until_a_source_changes()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = factory.NewDatabaseConnectionString("demand");
        try
        {
            await ApiFactory.CreateSchemaAsync(database, ct);
            var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
            var feed = new TestCatalogFeed { IsReady = false, Items = [TestCatalogFeed.Item("1", "Rojo")] };
            await using var host = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:appdb", database);
                builder.ConfigureTestServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                    services.RemoveAll<IStructuredCatalogFeed>();
                    services.AddSingleton<IStructuredCatalogFeed>(feed);
                });
            });
            var registrar = host.Services.GetRequiredService<HangfireRecurringJobRegistrar>();
            await registrar.RegisterAllAsync(ct);
            using var connection = host.Services.GetRequiredService<JobStorage>().GetConnection();
            var job = Assert.Single(connection.GetRecurringJobs(), job => job.Id == FormCatalogFeedJob.Id);
            Assert.Equal(Cron.Never(), job.Cron);
            Assert.True(await registrar.TryRunAsync(job.Id, ct));
            string? Schedule() => Assert.Single(connection.GetRecurringJobs(), row => row.Id == job.Id).Cron;
            Assert.Equal(Cron.Never(), Schedule());

            feed.IsReady = true;
            await registrar.RegisterAllAsync(ct);
            Assert.Equal("*/5 * * * *", Schedule());
            await host.Services.GetRequiredService<FormCatalogFeedProcessor>().ProcessDueAsync(ct);
            Assert.Equal(1, feed.Reads);
            await registrar.RegisterAllAsync(ct);
            await registrar.RegisterAllAsync(ct);
            Assert.Equal(Cron.Never(), Schedule());
            await using var observer = new NpgsqlConnection(database);
            await observer.OpenAsync(ct);
            await using var wake = new NpgsqlCommand("SELECT due_at FROM dispatch.events WHERE rebuildable", observer);
            var due = clock.GetUtcNow().UtcDateTime.AddDays(1);
            await using var reader = await wake.ExecuteReaderAsync(ct);
            Assert.True(await reader.ReadAsync(ct));
            var alarm = reader.GetDateTime(0);
            Assert.InRange(alarm, due.AddMinutes(-1), due.AddTicks(-1));
            Assert.False(await reader.ReadAsync(ct));
            clock.Advance(alarm - clock.GetUtcNow().UtcDateTime);
            await registrar.RegisterAllAsync(ct);
            Assert.Equal("*/5 * * * *", Schedule());
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }
}
