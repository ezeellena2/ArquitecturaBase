using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ArquitecturaBase.Infrastructure.Messaging;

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
                var route = services.GetServices<DispatchRoute>().Single(row => row.MessageType == typeof(TMessage));
                var queue = route.Queue(route.Partition(message));
                envelopeId = Assert.Single(await db.Database.SqlQuery<Guid>($"""
                    SELECT id AS "Value" FROM dispatch.events
                    WHERE completed_at IS NULL AND queue = {queue} AND due_at > statement_timestamp()
                    """).ToListAsync(ct));
            }

            await using (var disabled = Start(enabled: false))
            {
                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                // Volver a publicar la misma señal vencida con el módulo apagado.
                await db.Database.ExecuteSqlAsync($"""
                    UPDATE dispatch.events SET due_at = statement_timestamp(), published_at = NULL WHERE id = {envelopeId};
                    SELECT pg_notify('dispatch_ready', '')
                    """, ct);

                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(20));
                while (!await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (
                        SELECT 1 FROM dispatch.events
                        WHERE id = {envelopeId} AND completed_at IS NULL AND published_at IS NOT NULL
                    ) AS "Value"
                    """).SingleAsync(deadline.Token))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), deadline.Token);
                }
                Assert.False(ran.Task.IsCompleted);
                Assert.False(await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM dispatch.events WHERE id = {envelopeId} AND failure IS NOT NULL) AS "Value"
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
