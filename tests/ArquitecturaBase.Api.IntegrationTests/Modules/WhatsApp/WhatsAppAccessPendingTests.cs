using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW3): encolar un código o invitación en la cola de acceso de WhatsApp publica <see cref="WhatsAppAccessPending"/> en la
/// misma unidad de trabajo y despierta su handler de Wolverine al confirmar, sin un worker que sondee cada 0,5 s; un rollback no
/// despierta nada; una vuelta que pide otra enseguida la recibe; un plazo mayor queda programado; y al arrancar, una entrega pendiente
/// recibe su aviso.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAccessPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_committed_login_code_wakes_the_handler_and_a_rollback_does_not()
    {
        var probe = new RoundProbe();
        await using var api = await IsolatedApiAsync(probe);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
            {
                Assert.True(await scope.ServiceProvider.GetRequiredService<IWhatsAppSendQueue>()
                    .TryEnqueueAsync(new WhatsAppLoginCodeMessage(TestPhones.Unique(), "es", "123456"), token));
                return Result.Failure(UserErrors.NotFound);
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        using var client = api.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/account/login-code/whatsapp",
            new { number = TestPhones.Unique().Value },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        var probe = new RoundProbe(TimeSpan.Zero, null);
        await using var api = await IsolatedApiAsync(probe);

        using var client = api.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/account/login-code/whatsapp",
            new { number = TestPhones.Unique().Value },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_returns_a_delay_schedules_the_next_notice_in_wolverine()
    {
        var probe = new RoundProbe(TimeSpan.FromMinutes(10));
        await using var api = await IsolatedApiAsync(probe);

        using var client = api.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/account/login-code/whatsapp",
            new { number = TestPhones.Unique().Value },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (await ScheduledCountAsync(api.Services) == 0)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact]
    public async Task A_delivery_waiting_at_startup_gets_its_notice_when_the_api_starts()
    {
        var connection = factory.NewDatabaseConnectionString("wa_access_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        try
        {
            await using (var offline = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:ProcessAccessInBackground", "false")
                .ConfigureTestServices(UseRealSendQueue)))
            {
                await offline.Services.SeedDatabaseAsync(Ct);
                using var client = offline.CreateClient();
                using var response = await client.PostAsJsonAsync(
                    "/account/login-code/whatsapp",
                    new { number = TestPhones.Unique().Value },
                    Ct);
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            }

            var probe = new RoundProbe();
            await using var started = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
                .ConfigureTestServices(services =>
                {
                    UseRealSendQueue(services);
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppAccessRoundService>(probe));
                }));
            _ = started.Server;

            Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    [Fact]
    public async Task A_due_message_survives_a_disabled_module_and_runs_when_enabled_again()
    {
        var connection = factory.NewDatabaseConnectionString("wa_access_disabled");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var probe = new RoundProbe();
        var controlId = Guid.NewGuid();
        WebApplicationFactory<Program> App(bool enabled) => factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Modules:WhatsApp:Enabled", enabled ? "true" : "false")
            .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.ConfigureWolverine(options => options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(100));
                if (enabled)
                {
                    UseRealSendQueue(services);
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppAccessRoundService>(probe));
                }
            }));

        try
        {
            await using (var before = App(true))
            {
                await using var scope = before.Services.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                {
                    var outbox = services.GetRequiredService<IMessageOutbox>();
                    var scheduledFor = factory.Clock.GetUtcNow().AddHours(1);
                    outbox.Schedule(new WhatsAppAccessPending(), scheduledFor);
                    outbox.Schedule(new WidgetTouched(controlId), scheduledFor);
                    return Task.FromResult(Result.Success());
                }, CommitPolicy.OnSuccess, Ct);
                Assert.Equal(1, await ScheduledCountAsync(before.Services));
            }

            IReadOnlyList<string> inboxStates;
            int deadLetters;
            await using (var disabled = App(false))
            {
                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                Assert.Equal(2, await db.Database.ExecuteSqlRawAsync("""
                    UPDATE wolverine.wolverine_incoming_envelopes SET execution_time = CURRENT_TIMESTAMP - INTERVAL '1 second'
                    WHERE status = 'Scheduled' AND (message_type LIKE '%WhatsAppAccessPending%' OR message_type LIKE '%WidgetTouched%')
                    """, Ct));
                Assert.True(await disabled.Services.GetRequiredService<WidgetTouchedProbe>().WaitAsync(controlId, Promptly, Ct));
                inboxStates = await db.Database.SqlQueryRaw<string>("""
                    SELECT status AS "Value" FROM wolverine.wolverine_incoming_envelopes
                    WHERE message_type LIKE '%WhatsAppAccessPending%'
                    """).ToListAsync(Ct);
                deadLetters = await db.Database.SqlQueryRaw<int>("""
                    SELECT COUNT(*)::integer AS "Value" FROM wolverine.wolverine_dead_letters
                    WHERE message_type LIKE '%WhatsAppAccessPending%'
                    """).SingleAsync(Ct);
            }

            await using var resumed = App(true);
            _ = resumed.Server;
            Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct),
                $"The notice did not resume. Inbox states while disabled: [{string.Join(", ", inboxStates)}]. Dead letters: {deadLetters}.");
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    private async Task<IsolatedWhatsAppApi> IsolatedApiAsync(RoundProbe probe)
    {
        var connection = factory.NewDatabaseConnectionString("wa_access_pending");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                UseRealSendQueue(services);
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppAccessRoundService>(probe));
            }));
        await api.Services.SeedDatabaseAsync(Ct);
        var startup = api.Services.GetServices<IHostedService>().OfType<WhatsAppAccessStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return new IsolatedWhatsAppApi(api, connection);
    }

    private static void UseRealSendQueue(IServiceCollection services)
    {
        services.RemoveAll<IWhatsAppSendQueue>();
        services.AddScoped<IWhatsAppSendQueue>(provider => provider.GetRequiredService<WhatsAppSendQueue>());
    }

    private static async Task<int> ScheduledCountAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
            .SqlQueryRaw<int>("""
                SELECT CAST(COUNT(*) AS integer) AS "Value" FROM wolverine.wolverine_incoming_envelopes
                WHERE status = 'Scheduled' AND message_type LIKE '%WhatsAppAccessPending%'
                """)
            .ToListAsync(Ct);
        return rows.Single();
    }

    private static async Task DropDatabaseAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        await db.Database.EnsureDeletedAsync(Ct);
    }

    private sealed class IsolatedWhatsAppApi(WebApplicationFactory<Program> api, string connection) : IAsyncDisposable
    {
        public IServiceProvider Services => api.Services;
        public HttpClient CreateClient() => api.CreateClient();

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            await DropDatabaseAsync(connection);
        }
    }

    private sealed class RoundProbe(params TimeSpan?[] answers) : IWhatsAppAccessRoundService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var answer = _answers.TryDequeue(out var next) ? next : null;
            _rounds.Writer.TryWrite(round);
            return Task.FromResult(answer);
        }

        public async Task<bool> WaitForRoundsAsync(int count, TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            try
            {
                for (var round = 0; round < count; round++)
                {
                    await _rounds.Reader.ReadAsync(timeout.Token);
                }

                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
