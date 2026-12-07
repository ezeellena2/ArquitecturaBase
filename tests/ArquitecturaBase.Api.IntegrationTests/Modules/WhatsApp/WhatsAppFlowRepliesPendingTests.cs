using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW2): una respuesta de Flow que guarda el webhook despierta a su handler de Wolverine, sin un worker que la
/// busque cada 30 s, aunque la entrada de texto esté apagada; y si la vuelta pide otra enseguida, la hay. El servicio es una
/// sonda: lo que hace con cada respuesta lo prueban sus tests.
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

    private WebApplicationFactory<Program> Api(FlowReplyProbe probe) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
        .UseSetting("WhatsApp:ProcessInboundInBackground", "false")
        .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Scoped<IWhatsAppFlowReplyService>(_ => probe))));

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

    /// <summary>Cuenta las vueltas y devuelve, en orden, lo que el test pide que diga cada una.</summary>
    private sealed class FlowReplyProbe(TimeSpan?[] answers) : IWhatsAppFlowReplyService
    {
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public Task<TimeSpan?> ProcessPendingAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            _rounds.Writer.TryWrite(round);
            return Task.FromResult(round <= answers.Length ? answers[round - 1] : null);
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
