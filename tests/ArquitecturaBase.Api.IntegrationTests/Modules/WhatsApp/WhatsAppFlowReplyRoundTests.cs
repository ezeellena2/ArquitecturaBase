using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed partial class WhatsAppFormSendingTests
{
    /// <summary>
    /// A1 (MW2a): una respuesta que falla una vez no espera a que llegue otra. La vuelta, con el lector real, pide volver cuando vence
    /// su reintento, y esa vuelta la captura.
    /// </summary>
    [Fact]
    public async Task A_flow_reply_that_fails_once_asks_for_its_retry_and_is_captured_when_it_comes_due()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock);
        var cloud = new CapturingWhatsAppCloudClient();
        var source = new CapturingStructuredFormSource();
        var snapshot = Snapshot();
        var question = snapshot.Questions[0];
        var records = new CapturingStructuredRecordPort(snapshot);
        await using var host = FormsHost(provider, cloud, source, clock).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IStructuredRecordSink>();
            services.AddSingleton<IStructuredRecordSink>(records);
            services.RemoveAll<IWhatsAppFlowProtector>();
            services.AddSingleton<IWhatsAppFlowProtector>(serviceProvider =>
                new FailingOnceFlowProtector(ActivatorUtilities.CreateInstance<WhatsAppFlowProtector>(serviceProvider)));
        }));
        var protector = Assert.IsType<FailingOnceFlowProtector>(host.Services.GetRequiredService<IWhatsAppFlowProtector>());
        using var author = await OperatorAsync(host, WhatsAppPermissions.Read, WhatsAppPermissions.Send, "formtemplates.publish");
        using var employee = await OperatorAsync(host, "formrecords.create");
        var senderId = Guid.Parse(author.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var employeeId = Guid.Parse(employee.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        source.Form = new StructuredFormSelectionRow(definitionId, versionId, 1, "FORM",
            new Dictionary<string, string> { ["es"] = "Formulario" }, 1,
            new Dictionary<string, string> { ["es"] = "Completar" });

        var channel = Assert.Single(host.Services.GetServices<IStructuredFormChannel>(), item => item.ChannelId == "phone");
        var check = (await channel.CheckAsync(snapshot, Ct)).Value!;
        var operationId = Guid.NewGuid();
        Assert.True((await channel.AcceptAsync(new StructuredFormPublicationRequest(operationId, definitionId, versionId, senderId,
            ["formtemplates.publish"], "test-publication-fingerprint", check.ProfileRevision,
            check.Cultures.Select(item => new StructuredFormPublicationCulture(item.Culture, item.CompilationFingerprint)).ToArray(),
            snapshot), Ct)).IsSuccess);
        var worker = host.Services.GetRequiredService<WhatsAppFlowProcessor>();
        for (var step = 0; step < 12; step++)
        {
            await worker.ProcessNextAsync(operationId, Ct);
            clock.Advance(TimeSpan.FromSeconds(16));
        }

        var contactId = await CreateLinkedContactAsync(employeeId, clock);
        using var choices = await author.GetAsync($"/api/whatsapp/chats/{contactId}/forms", Ct);
        Assert.Equal(HttpStatusCode.OK, choices.StatusCode);
        var context = (await choices.ReadJsonAsync()).GetProperty("recipientContextRevision").GetString();
        using var accepted = await author.PostAsJsonAsync($"/api/whatsapp/chats/{contactId}/form-messages", new
        {
            requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
            expectedRecipientContextRevision = context, message = "Completá este formulario",
        }, Ct);
        Assert.True(accepted.StatusCode == HttpStatusCode.Accepted, await accepted.Content.ReadAsStringAsync(Ct));
        await new WhatsAppOutgoingDriver(host.Services).ProcessContactAsync(contactId, Ct);
        var sent = Assert.IsType<WhatsAppFlowMessageResponse>(Assert.Single(cloud.Messages));

        var waMessageId = await PostFlowReplyAsync(author, contactId, clock, new JsonObject
        {
            ["flow_token"] = sent.FlowToken,
            [question.Key] = "Persona",
        });
        protector.FailNextReadOf = versionId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            Assert.Equal(WhatsAppFlowReplyRoundService.RetryDelay,
                await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowReplyRoundService>().ProcessPendingAsync(Ct));
        }

        var failed = await ReplyAsync(waMessageId);
        Assert.Null(failed.ProcessedAtUtc);
        Assert.Equal(1, failed.FlowReplyFailureCount);
        Assert.DoesNotContain(records.Captures, capture => capture.VersionId == versionId);

        clock.Advance(WhatsAppFlowReplyRoundService.RetryDelay);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowReplyRoundService>().ProcessPendingAsync(Ct);
        }

        var captured = await ReplyAsync(waMessageId);
        Assert.Equal(WhatsAppFlowCaptureState.Completed, captured.FlowCaptureState);
        Assert.NotNull(captured.ProcessedAtUtc);
        var capture = Assert.Single(records.Captures, item => item.VersionId == versionId);
        Assert.Equal("Persona", capture.Answers[question.Key]);
    }

    private async Task<string> PostFlowReplyAsync(HttpClient client, Guid contactId, TimeProvider clock, JsonObject answers)
    {
        var waId = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppContact>()
            .Where(contact => contact.Id == contactId).Select(contact => contact.WaId).SingleAsync(Ct));
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        var inbound = MetaWebhook.Text(waMessageId, waId, null, clock.GetUtcNow().UtcDateTime, "ignored");
        inbound.Remove("text");
        inbound["type"] = "interactive";
        inbound["interactive"] = new JsonObject
        {
            ["type"] = "nfm_reply",
            ["nfm_reply"] = new JsonObject { ["name"] = "flow", ["body"] = "Sent", ["response_json"] = answers.ToJsonString() },
        };
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(waId, null, "Persona")], messages: [inbound]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return waMessageId;
    }

    private Task<WhatsAppMessage> ReplyAsync(string waMessageId) => factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>()
        .AsNoTracking().SingleAsync(message => message.WaMessageId == waMessageId, Ct));

    /// <summary>
    /// The real protector, whose next read of a projection of <see cref="FailNextReadOf"/> fails once, as in a copy that does not know
    /// a member of it (H25): the reply waits for its retry. The base is the collection's, so other versions read as always.
    /// </summary>
    private sealed class FailingOnceFlowProtector(IWhatsAppFlowProtector inner) : IWhatsAppFlowProtector
    {
        public Guid? FailNextReadOf { get; set; }

        public byte[] ProtectManifest(Guid operationId, Guid neutralOperationId, Guid versionId, WhatsAppFlowStoredManifest manifest) =>
            inner.ProtectManifest(operationId, neutralOperationId, versionId, manifest);

        public WhatsAppFlowStoredManifest ReadManifest(Guid operationId, Guid neutralOperationId, Guid versionId, byte[] protectedManifest) =>
            inner.ReadManifest(operationId, neutralOperationId, versionId, protectedManifest);

        public byte[] ProtectProjection(Guid operationId, Guid bindingId, Guid versionId, string culture, WhatsAppFlowProjection projection) =>
            inner.ProtectProjection(operationId, bindingId, versionId, culture, projection);

        public WhatsAppFlowProjection ReadProjection(Guid operationId, Guid bindingId, Guid versionId, string culture, byte[] protectedProjection)
        {
            if (FailNextReadOf == versionId)
            {
                FailNextReadOf = null;
                throw new JsonException("A member this copy does not know.");
            }

            return inner.ReadProjection(operationId, bindingId, versionId, culture, protectedProjection);
        }
    }
}
