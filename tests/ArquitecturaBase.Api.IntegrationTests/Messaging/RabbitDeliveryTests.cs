using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Infrastructure.Emails.Messaging;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

[Collection(ApiTestGroup.Name)]
public sealed class RabbitDeliveryTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_writer_without_a_consumer_wakes_the_other_host_only_after_commit_even_for_the_last_email()
    {
        await using var rabbit = new RabbitScenario();
        await rabbit.Broker.StartAsync(Ct);
        var db = factory.NewDatabaseConnectionString("dispatch");

        WebApplicationFactory<Program> Host(bool consume) => factory.WithWebHostBuilder(builder =>
        {
            rabbit.Configure(builder);
            builder.UseSetting("ConnectionStrings:appdb", db)
                .UseSetting("Email:ProcessInBackground", consume ? "true" : "false");
        });

        try
        {
            await ApiFactory.CreateSchemaAsync(db, Ct);
            await using var observer = new NpgsqlConnection(db);
            await observer.OpenAsync(Ct);

            await using var reader = Host(true);
            await reader.Services.SeedDatabaseAsync(Ct);
            var startup = reader.Services.GetServices<IHostedService>().OfType<EmailDeliveryStartup>().Single();
            await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(20), Ct);
            await using var writer = Host(false);
            using var client = writer.CreateClient();
            var cancelled = TestEmails.Unique("rolled-back");
            await using (var scope = writer.Services.CreateAsyncScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
                {
                    Assert.True(await scope.ServiceProvider.GetRequiredService<IEmailQueue>()
                        .TryEnqueueAsync(new EmailMessage(cancelled, "Asunto", "<p>Hola</p>", "Hola"), token));
                    return Result.Failure(UserErrors.NotFound);
                }, CommitPolicy.OnSuccess, Ct);
                Assert.True(result.IsFailure);
            }

            var target = TestEmails.Unique("last");
            using var response = await client.PostAsJsonAsync("/account/login-code", new { email = target }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            await factory.EmailSender.WaitForAsync(target);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            await using var closed = new NpgsqlCommand("""
                SELECT NOT EXISTS (SELECT FROM "QueuedDeliveries")
                  AND to_regclass('wolverine.wolverine_incoming_envelopes') IS NULL
                  AND (SELECT count(*) FROM dispatch.events WHERE queue = 'email-delivery'
                      AND published_at IS NOT NULL AND completed_at IS NOT NULL) = 1
                """, observer);
            while (await closed.ExecuteScalarAsync(timeout.Token) is not true)
                await Task.Delay(50, timeout.Token);

            Assert.Equal(0, factory.EmailSender.AttemptsFor(cancelled));
            Assert.Equal(1, factory.EmailSender.AttemptsFor(target));

            // Simula perder una cola confirmada sin recibo y a la vez la sesión del publicador.
            // La única señal de recuperación es la reconexión, sin otra alta que despierte al lector.
            await using var lost = new NpgsqlCommand("""
                INSERT INTO dispatch.events(origin,queue,payload,due_at,published_at)
                SELECT origin,'email-delivery','{}',clock_timestamp() + interval '3 seconds',clock_timestamp()
                FROM dispatch.installation RETURNING id
                """, observer);
            var lostId = Assert.IsType<Guid>(await lost.ExecuteScalarAsync(Ct));
            await using var disconnect = new NpgsqlCommand("""
                SELECT pg_terminate_backend(pid) FROM pg_locks WHERE locktype = 'advisory'
                    AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                    AND classid = 185273099 AND objid = 1 AND granted
                """, observer);
            Assert.Equal(true, await disconnect.ExecuteScalarAsync(Ct));
            await using var recovered = new NpgsqlCommand("""
                SELECT completed_at >= due_at AND failure IS NULL FROM dispatch.events WHERE id = $1
                """, observer);
            recovered.Parameters.AddWithValue(lostId);
            while (await recovered.ExecuteScalarAsync(timeout.Token) is not true)
                await Task.Delay(100, timeout.Token);
            Assert.Equal(1, factory.EmailSender.AttemptsFor(target));

            // Se cae el broker antes de un nuevo commit. No cambia el puerto y no hay otra petición tras volver.
            var stopped = await rabbit.Broker.ExecAsync(["rabbitmqctl", "stop_app"], Ct);
            Assert.Equal(0, stopped.ExitCode);
            var offline = TestEmails.Unique("broker-offline");
            using var queued = await client.PostAsJsonAsync("/account/login-code", new { email = offline }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
            await using var pending = new NpgsqlCommand("""
                SELECT id FROM dispatch.events WHERE queue = 'email-delivery' AND published_at IS NULL AND completed_at IS NULL
                """, observer);
            var pendingId = Assert.IsType<Guid>(await pending.ExecuteScalarAsync(Ct));
            Assert.Equal(0, factory.EmailSender.AttemptsFor(offline));
            var restarted = await rabbit.Broker.ExecAsync(["rabbitmqctl", "start_app"], Ct);
            Assert.Equal(0, restarted.ExitCode);
            using var recovery = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            recovery.CancelAfter(TimeSpan.FromSeconds(60));
            recovered.Parameters[0].Value = pendingId;
            while (await recovered.ExecuteScalarAsync(recovery.Token) is not true)
                await Task.Delay(100, recovery.Token);
            Assert.Equal(1, factory.EmailSender.AttemptsFor(offline));
            Assert.Equal(1, factory.EmailSender.AttemptsFor(target));
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }
}
