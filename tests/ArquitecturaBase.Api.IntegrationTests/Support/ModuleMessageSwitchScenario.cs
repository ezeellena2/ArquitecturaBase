using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

internal static class ModuleMessageSwitchScenario
{
    public static async Task VerifyAsync<TMessage>(ApiFactory factory, string module, TMessage message,
        Action<IServiceCollection, Func<Task<TimeSpan?>>> registerProbe, CancellationToken ct)
        where TMessage : class
    {
        var connection = factory.NewDatabaseConnectionString("ab314_message_switch");
        await ApiFactory.CreateSchemaAsync(connection, ct);
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduledFor = TimeProvider.System.GetUtcNow().AddHours(1);

        // Every host runs the background work of all modules: the database goes at the end, with the connections it keeps.
        try
        {
            Guid envelopeId;
            await using (var before = Start(enabled: true))
            {
                await using var scope = before.Services.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                {
                    services.GetRequiredService<IMessageOutbox>().Schedule(message, scheduledFor);
                    return Task.FromResult(Result.Success());
                }, CommitPolicy.OnSuccess, ct);
                var db = services.GetRequiredService<ApplicationDbContext>();
                var typePattern = $"%{typeof(TMessage).Name}%";
                envelopeId = Assert.Single(await db.Database.SqlQuery<Guid>($"""
                    SELECT id AS "Value" FROM wolverine.wolverine_incoming_envelopes
                    WHERE status = 'Scheduled' AND message_type LIKE {typePattern}
                    """).ToListAsync(ct));
            }

            await using (var disabled = Start(enabled: false))
            {
                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var past = TimeProvider.System.GetUtcNow().AddSeconds(-10);
                Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
                    UPDATE wolverine.wolverine_incoming_envelopes SET execution_time = {past}
                    WHERE id = {envelopeId}
                    """, ct));

                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(20));
                while (!await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (
                        SELECT 1 FROM wolverine.wolverine_incoming_envelopes
                        WHERE id = {envelopeId} AND status = 'Scheduled' AND execution_time > {past}
                    ) AS "Value"
                    """).SingleAsync(deadline.Token))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
                }
                Assert.False(ran.Task.IsCompleted);
                Assert.False(await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM wolverine.wolverine_dead_letters WHERE id = {envelopeId}) AS "Value"
                    """).SingleAsync(ct));
            }

            await using var resumed = Start(enabled: true);
            _ = resumed.Server;
            await ran.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(connection);
        }

        WebApplicationFactory<Program> Start(bool enabled) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", connection);
            foreach (var registration in ApiTestModules.All)
            {
                registration.EnableBackgroundProcessing(builder);
            }
            builder.UseSetting($"Modules:{module}:Enabled", enabled ? "true" : "false");
            builder.ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton(TimeProvider.System));
                services.ConfigureWolverine(options => options.Durability.ScheduledJobPollingTime = TimeSpan.FromSeconds(1));
                if (enabled)
                {
                    registerProbe(services, () =>
                    {
                        ran.TrySetResult();
                        return Task.FromResult<TimeSpan?>(null);
                    });
                }
            });
        });
    }
}
