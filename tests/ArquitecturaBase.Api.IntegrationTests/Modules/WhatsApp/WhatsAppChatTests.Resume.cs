using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed partial class WhatsAppChatTests
{
    [Fact]
    public async Task A_resume_template_leaves_text_closed_until_the_recipient_presses_the_template_button()
    {
        var phone = MetaWebhook.UniqueWaId();
        var userIdentifier = MetaWebhook.UniqueBsuid();
        var previous = Now.AddHours(-25);
        await PostWebhookAsync(MetaWebhook.Build(
            contacts: [MetaWebhook.Contact(phone, userIdentifier, "Contacto de prueba")],
            messages: [MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), phone, userIdentifier, previous, "Hola")]));
        var contactId = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppContact>()
            .Where(contact => contact.WaId == phone).Select(contact => contact.Id).SingleAsync(Ct));
        var sender = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var reader = await OperatorAsync(WhatsAppPermissions.Read);
        var template = new WhatsAppApprovedChatTemplate("retomar_conversacion", "es", "¿Querés continuar la conversación?", "Continuar");
        var providerMessageId = MetaWebhook.UniqueWaMessageId();
        var meta = new FakeMetaHandler(_ => FakeMetaHandler.Success(providerMessageId));
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IWhatsAppChatTemplates>(new ResumeTemplateCatalog(template));
            services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => meta);
        }));
        using var client = host.CreateClient();
        var route = $"/api/whatsapp/chats/{contactId}";
        var resumePath = route + "/resume-template";

        using var preview = await client.SendAsync(HttpMethod.Get, resumePath, userId: sender.ToString());
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var approved = await preview.ReadJsonAsync();
        Assert.Equal(template.Body, approved.GetProperty("body").GetString());
        Assert.Equal(template.ButtonText, approved.GetProperty("buttonText").GetString());
        var revision = approved.GetProperty("revision").GetString();
        Assert.False(string.IsNullOrEmpty(revision));

        using var readOnly = await client.SendAsync(HttpMethod.Get, resumePath, userId: reader.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, readOnly.StatusCode);
        using var withoutConsent = await client.SendAsync(HttpMethod.Post, resumePath, JsonContent.Create(
            new { requestId = Guid.NewGuid(), consentConfirmed = false, expectedTemplateRevision = revision }), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, withoutConsent.StatusCode);
        using var outdated = await client.SendAsync(HttpMethod.Post, resumePath, JsonContent.Create(
            new { requestId = Guid.NewGuid(), consentConfirmed = true, expectedTemplateRevision = new string('0', 64) }), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.Conflict, outdated.StatusCode);

        var request = new { requestId = Guid.NewGuid(), consentConfirmed = true, expectedTemplateRevision = revision };
        using var submitted = await client.SendAsync(HttpMethod.Post, resumePath, JsonContent.Create(request), userId: sender.ToString());
        using var replayed = await client.SendAsync(HttpMethod.Post, resumePath, JsonContent.Create(request), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, replayed.StatusCode);
        var outgoing = await submitted.ReadJsonAsync();
        Assert.Equal(outgoing.GetProperty("id").GetGuid(), (await replayed.ReadJsonAsync()).GetProperty("id").GetGuid());
        Assert.Equal("QuickReplies", outgoing.GetProperty("kind").GetString());
        Assert.Equal("Continuar", Assert.Single(outgoing.GetProperty("quickReplies").EnumerateArray()).GetString());

        await new WhatsAppOutgoingDriver(host.Services).ProcessContactAsync(contactId, Ct);
        Assert.Equal(1, meta.Calls);
        using var wire = JsonDocument.Parse(Assert.Single(meta.Requests).Body!);
        Assert.Equal("template", wire.RootElement.GetProperty("type").GetString());
        var sentTemplate = wire.RootElement.GetProperty("template");
        Assert.Equal(template.Name, sentTemplate.GetProperty("name").GetString());
        var replyButton = Assert.Single(sentTemplate.GetProperty("components").EnumerateArray());
        Assert.Equal("quick_reply", replyButton.GetProperty("sub_type").GetString());
        var payload = Assert.Single(replyButton.GetProperty("parameters").EnumerateArray()).GetProperty("payload").GetString();
        await PostWebhookAsync(MetaWebhook.Build(statuses: [MetaWebhook.Status(providerMessageId, "delivered", Now)]));
        using var stillClosed = await client.SendAsync(HttpMethod.Post, route + "/messages",
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Seguimos por acá" }), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.Conflict, stillClosed.StatusCode);
        Assert.Equal(WhatsAppChatErrors.WindowClosedCode, (await stillClosed.ReadJsonAsync()).GetProperty("code").GetString());

        var response = MetaWebhook.Build(contacts: [MetaWebhook.Contact(phone, userIdentifier, "Contacto de prueba")],
            messages: [MetaWebhook.TemplateButton(MetaWebhook.UniqueWaMessageId(), phone, userIdentifier, Now, payload!, "Continuar")]);
        await PostWebhookAsync(response);
        await PostWebhookAsync(response);
        using var thread = await client.SendAsync(HttpMethod.Get, route + "/messages", userId: sender.ToString());
        var detail = await thread.ReadJsonAsync();
        Assert.Equal(Now, detail.GetProperty("contact").GetProperty("lastInboundAtUtc").GetDateTime());
        Assert.Equal(2, detail.GetProperty("contact").GetProperty("lastInboundSequence").GetInt64());
        using var text = await client.SendAsync(HttpMethod.Post, route + "/messages",
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Seguimos por acá" }), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.Accepted, text.StatusCode);
        var textId = (await text.ReadJsonAsync()).GetProperty("id").GetGuid();
        await factory.ExecuteScopeAsync(async services =>
        {
            var dispatch = services.GetRequiredService<IWhatsAppChatDispatchService>();
            var reserved = await dispatch.ReserveAsync(contactId, Ct);
            Assert.Equal(textId, reserved.Value.Operation?.Id);
            return await dispatch.CompleteAsync(contactId, textId, MetaWebhook.UniqueWaMessageId(), false, Ct);
        });
    }

    private sealed class ResumeTemplateCatalog(WhatsAppApprovedChatTemplate template) : IWhatsAppChatTemplates
    {
        public Task<Result<WhatsAppApprovedChatTemplate>> FindResumeAsync(CancellationToken ct) =>
            Task.FromResult(Result.Success(template));

        public Task<Result<WhatsAppApprovedChatTemplate>> FindFlowAsync(string flowId, string culture, string startScreen, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
