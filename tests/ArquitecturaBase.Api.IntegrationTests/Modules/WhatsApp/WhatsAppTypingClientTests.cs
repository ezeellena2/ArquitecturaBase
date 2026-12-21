using System.Net;
using System.Text.Json.Nodes;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// AB-437: «escribiendo…» on the person's message, as Meta documents its typing indicator (confirmed on 2026-12-21): one POST to the
/// messages of the number that marks the message read and shows the dots until the answer arrives or 25 s go by. Losing it only costs
/// the dots, so every failure is a result, never an exception, and nothing is retried.
/// </summary>
public sealed class WhatsAppTypingClientTests
{
    private const string PhoneNumberId = "1234567890";
    private const string WaMessageId = "wamid.fictitious-typing";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_indicator_marks_the_persons_message_read_with_typing_as_Meta_documents()
    {
        var meta = new FakeMetaHandler(_ => Accepted());

        var result = await Client(meta).ShowAsync(WaMessageId, Ct);

        Assert.True(result.Shown);
        var request = Assert.Single(meta.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://graph.facebook.com/v25.0/1234567890/messages", request.Uri.ToString());
        Assert.Equal("Bearer test-access-token", request.Authorization);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(
            """{"messaging_product":"whatsapp","status":"read","message_id":"wamid.fictitious-typing","typing_indicator":{"type":"text"}}"""),
            JsonNode.Parse(request.Body!)), request.Body);
    }

    [Fact]
    public async Task A_rejection_of_Meta_is_not_shown_and_keeps_its_code()
    {
        var meta = new FakeMetaHandler(_ => FakeMetaHandler.Error(HttpStatusCode.BadRequest, 131009));

        var result = await Client(meta).ShowAsync(WaMessageId, Ct);

        Assert.Equal((false, 131009), (result.Shown, result.MetaErrorCode));
        Assert.Single(meta.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"success":false}""")]
    [InlineData(HttpStatusCode.OK, "<html>proxy</html>")]
    [InlineData(HttpStatusCode.BadGateway, "")]
    public async Task An_answer_that_does_not_say_success_is_not_shown(HttpStatusCode status, string body)
    {
        var meta = new FakeMetaHandler(_ => FakeMetaHandler.Json(status, body));

        var result = await Client(meta).ShowAsync(WaMessageId, Ct);

        Assert.False(result.Shown);
        Assert.Single(meta.Requests);
    }

    [Fact]
    public async Task The_network_or_a_timeout_is_not_shown_and_is_not_retried()
    {
        var network = new ThrowingHandler(new HttpRequestException("Fictitious failure.", null, HttpStatusCode.ServiceUnavailable));
        var timeout = new ThrowingHandler(new TaskCanceledException("Fictitious timeout."));

        Assert.False((await Client(network).ShowAsync(WaMessageId, Ct)).Shown);
        Assert.False((await Client(timeout).ShowAsync(WaMessageId, Ct)).Shown);
        Assert.Equal((1, 1), (network.Calls, timeout.Calls));
    }

    private static HttpResponseMessage Accepted() => FakeMetaHandler.Json(HttpStatusCode.OK, """{"success":true}""");

    private static WhatsAppTypingClient Client(HttpMessageHandler handler) => new(
        new HttpClient(handler) { BaseAddress = WhatsAppCloudClient.GraphApiAddress },
        Options.Create(new WhatsAppOptions { WabaId = "123", PhoneNumberId = PhoneNumberId, AccessToken = "test-access-token" }));

    private sealed class ThrowingHandler(Exception exception) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromException<HttpResponseMessage>(exception);
        }
    }
}
