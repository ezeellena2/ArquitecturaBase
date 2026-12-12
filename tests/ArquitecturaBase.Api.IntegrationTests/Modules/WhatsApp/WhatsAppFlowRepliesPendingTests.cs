using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW2): una respuesta de Flow que guarda el webhook despierta a su handler de Wolverine, sin un worker que la
/// busque cada 30 s, aunque la entrada de texto esté apagada; si la vuelta pide otra enseguida, la hay, y dos avisos no corren sus
/// vueltas a la vez (van en una cola secuencial). La vuelta es una
/// sonda: lo que hace con cada respuesta lo prueban sus tests. Al arrancar (A1), una respuesta que quedó pendiente se procesa sin
/// un webhook nuevo, con el servicio real y en una base propia.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppFlowRepliesPendingTests(ApiFactory factory)
{
    // Muy por debajo de la revisión de 30 s de Wolverine: el aviso sale en el acto.
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_saved_flow_reply_wakes_its_handler_with_text_processing_off()
    {
        var probe = new FlowReplyProbe([null]);
        await using var api = Api(probe);

        await PostFlowReplyAsync(api);

        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        var probe = new FlowReplyProbe([TimeSpan.Zero, null]);
        await using var api = Api(probe);

        await PostFlowReplyAsync(api);

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
    }

    [Fact]
    public async Task Two_notices_never_run_their_rounds_at_the_same_time()
    {
        var probe = new FlowReplyProbe([null, null]) { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var api = Api(probe);

        await PostFlowReplyAsync(api);
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        await PostFlowReplyAsync(api);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);

        Assert.Equal(1, probe.Rounds);
        probe.Hold.SetResult();
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        Assert.Equal(1, probe.MostAtOnce);
    }

    [Fact]
    public async Task A_flow_reply_left_pending_is_processed_when_the_api_starts_without_a_new_webhook()
    {
        // A base of its own: at startup the round reads every pending reply, and the collection's has those other tests leave.
        var connection = factory.NewDatabaseConnectionString("wa_flow_replies_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        try
        {
            var waMessageId = MetaWebhook.UniqueWaMessageId();
            await using (var offline = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", connection)))
            {
                await offline.Services.SeedDatabaseAsync(Ct);

                // Saved while nothing processed it, as with the Flows off: no webhook announces it again.
                await using var scope = offline.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var now = factory.Clock.GetUtcNow().UtcDateTime;
                var contact = WhatsAppContact.Create(MetaWebhook.UniqueWaId(), null, "Persona", now);
                db.Set<WhatsAppContact>().Add(contact);
                db.Set<WhatsAppMessage>().Add(WhatsAppMessage.Inbound(contact.Id, waMessageId, WhatsAppMessageKind.FlowReply,
                    null, null, now, [1]));
                await db.SaveChangesAsync(Ct);
            }

            await using var started = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
                .UseSetting("WhatsApp:ProcessInboundInBackground", "false"));
            _ = started.Server;

            Assert.True(await ProcessedAsync(started, waMessageId, Promptly, Ct));
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    private WebApplicationFactory<Program> Api(FlowReplyProbe probe) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
        .UseSetting("WhatsApp:ProcessInboundInBackground", "false")
        .ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IWhatsAppFlowReplyRoundService>(_ => probe));
            // Without the startup's notice: the collection's base keeps replies other tests leave pending, and these tests count the
            // rounds of the webhook's.
            services.Remove(services.Single(service => service.ImplementationType == typeof(WhatsAppFlowRepliesStartup)));
        }));

    private async Task PostFlowReplyAsync(WebApplicationFactory<Program> api)
    {
        var waId = MetaWebhook.UniqueWaId();
        var inbound = MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), waId, null, factory.Clock.GetUtcNow().UtcDateTime, "ignored");
        inbound.Remove("text");
        inbound["type"] = "interactive";
        inbound["interactive"] = new JsonObject
        {
            ["type"] = "nfm_reply",
            ["nfm_reply"] = new JsonObject { ["name"] = "flow", ["body"] = "Sent", ["response_json"] = "{\"flow_token\":\"unknown\"}" },
        };
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(waId, null, "Persona")], messages: [inbound]);

        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/webhooks/whatsapp", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Si la respuesta quedó procesada en la base del host antes de que pase la paciencia.</summary>
    private static async Task<bool> ProcessedAsync(WebApplicationFactory<Program> api, string waMessageId, TimeSpan patience,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(patience);
        try
        {
            while (true)
            {
                await using (var scope = api.Services.CreateAsyncScope())
                {
                    if (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
                            .AnyAsync(message => message.WaMessageId == waMessageId && message.ProcessedAtUtc != null, timeout.Token))
                    {
                        return true;
                    }
                }

                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task DropDatabaseAsync(string connection)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        options.UseNpgsql(connection);
        options.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(options.Options);
        await db.Database.EnsureDeletedAsync(Ct);
    }

    /// <summary>
    /// Cuenta las vueltas y cuántas corren a la vez, y devuelve, en orden, lo que el test pide que diga cada una; la primera puede
    /// quedar retenida hasta que el test la suelte.
    /// </summary>
    private sealed class FlowReplyProbe(TimeSpan?[] answers) : IWhatsAppFlowReplyRoundService
    {
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;
        private int _running;
        private int _mostAtOnce;

        public TaskCompletionSource? Hold { get; init; }
        public int Rounds => Volatile.Read(ref _count);
        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public async Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _mostAtOnce, running);
            _rounds.Writer.TryWrite(round);
            try
            {
                if (round == 1 && Hold is { } hold) await hold.Task.WaitAsync(cancellationToken);
                return round <= answers.Length ? answers[round - 1] : null;
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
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
