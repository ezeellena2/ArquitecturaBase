using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

[Collection(ApiTestGroup.Name)]
public sealed class DispatchReactivationTests(ApiFactory factory)
{
    [Fact]
    public async Task A_new_leader_recovers_more_than_a_page_of_notices_with_the_same_due_time_without_another_signal()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = factory.NewDatabaseConnectionString("reactivate");
        await ApiFactory.CreateSchemaAsync(database, ct);
        try
        {
            Guid origin;
            await using (var first = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database)))
                origin = first.Services.GetRequiredService<DispatchStore>().Origin;

            var ids = Enumerable.Range(0, 129).Select(_ => Guid.NewGuid()).ToArray();
            await using var connection = new NpgsqlConnection(database);
            await connection.OpenAsync(ct);
            await using var enqueue = new NpgsqlCommand("""
                SELECT dispatch.enqueue($1, 'widget-touched', jsonb_build_object('WidgetId', id), statement_timestamp(), 0)
                FROM unnest($2::uuid[]) AS id
                """, connection);
            enqueue.Parameters.AddWithValue(origin);
            enqueue.Parameters.AddWithValue(ids);
            await enqueue.ExecuteNonQueryAsync(ct);
            await using var resumed = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
            var probe = resumed.Services.GetRequiredService<WidgetTouchedProbe>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await using var receipts = new NpgsqlCommand("""
                SELECT count(*) FROM dispatch.events WHERE queue = 'widget-touched'
                  AND published_at IS NOT NULL AND completed_at IS NOT NULL AND failure IS NULL
                """, connection);
            while ((long)(await receipts.ExecuteScalarAsync(timeout.Token))! != ids.Length)
                await Task.Delay(100, timeout.Token);
            Assert.All(ids, id => Assert.True(probe.Handled(id)));
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }
}
