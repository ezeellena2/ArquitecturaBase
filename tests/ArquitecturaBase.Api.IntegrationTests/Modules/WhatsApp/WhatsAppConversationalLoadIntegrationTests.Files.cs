using System.Net;
using System.Security.Cryptography;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-338, E5 with PostgreSQL and the real processor: a photo from the signed webhook, with a load in course, is downloaded at once (Meta
// simulated), copied without reading it, attached by the server to the load's question of photos and shown in the summary; «Confirmar»
// captures it with the photo sealed. Formularios is the neutral owner of the other tests of the load.
public sealed partial class WhatsAppConversationalLoadIntegrationTests
{
    private static readonly Guid PhotosField = Guid.Parse("0193a5c2-0000-7000-8000-0000000003c1");

    [Fact]
    public async Task A_photo_from_the_webhook_is_attached_to_the_load_by_the_real_processor_and_confirmed_with_it()
    {
        var sink = new ConversationalLoadRecordSink();
        var probe = new WhatsAppDocumentProbe { Bytes = Jpeg() };
        await using var host = await CreateFilesHostAsync(sink, probe);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        var waMessageId = await ReceivePhotoAsync(host, contact, probe);
        // The burst of the person is over, if the installation has an agent that waits for it.
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        for (var round = 0; round < 4 && await OutgoingCountAsync(host, contact) == 0; round++)
            await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        var photo = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == waMessageId, Ct));
        Assert.Equal((WhatsAppDocumentState.Stored, (Guid?)null), (photo.DocumentState, photo.DocumentRequestId));
        Assert.Empty(host.Operations.SubmitRequests);
        var attached = await LoadAsync(host, load.Id);
        Assert.Equal([new(PhotosField, 0, photo.Id, "photo")], attached.Files);
        Assert.Equal(0, attached.InterpretedCount);
        var summary = await LatestOutgoingAsync(host, contact);
        Assert.StartsWith("Sumé la foto a *Fotos* (1 de 3).", summary.Body, StringComparison.Ordinal);
        Assert.Contains("*Fotos:* 1 (la de las ", summary.Body, StringComparison.Ordinal);

        await TapAsync(host, contact, attached, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var captured = Assert.Single(sink.Captures);
        var file = Assert.Single(captured.Files!);
        Assert.Equal((PhotosField, $"whatsapp/documents/{photo.Id:N}.jpg", "image/jpeg", Convert.ToHexStringLower(SHA256.HashData(probe.Bytes))),
            (file.FieldId, file.SourceId, file.ContentType, file.Sha256));
        Assert.Equal(probe.Bytes, file.Content);
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
    }

    [Fact]
    public async Task Two_photos_sent_in_a_row_are_both_attached_in_order_and_confirmed_together()
    {
        var sink = new ConversationalLoadRecordSink();
        var probe = new WhatsAppDocumentProbe { Bytes = Jpeg() };
        await using var host = await CreateFilesHostAsync(sink, probe);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromMinutes(11));

        var firstWaId = await ReceivePhotoAsync(host, contact, probe);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        var secondWaId = await ReceivePhotoAsync(host, contact, probe);
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        for (var round = 0; round < 6 && (await LoadAsync(host, load.Id)).Files.Count < 2; round++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        }

        var first = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == firstWaId, Ct));
        var second = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .SingleAsync(row => row.WaMessageId == secondWaId, Ct));
        Assert.Empty(host.Operations.SubmitRequests);
        var attached = await LoadAsync(host, load.Id);
        Assert.Equal([new(PhotosField, 0, first.Id, "photo"), new(PhotosField, 1, second.Id, "photo")], attached.Files);
        Assert.Equal(0, attached.InterpretedCount);
        var summary = await LatestOutgoingAsync(host, contact);
        Assert.StartsWith("Sumé la foto a *Fotos* (2 de 3).", summary.Body, StringComparison.Ordinal);
        Assert.Contains("*Fotos:* 2 (las de las ", summary.Body, StringComparison.Ordinal);

        await TapAsync(host, contact, attached, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var captured = Assert.Single(sink.Captures);
        Assert.Equal(2, captured.Files!.Count);
        Assert.Equal([$"whatsapp/documents/{first.Id:N}.jpg", $"whatsapp/documents/{second.Id:N}.jpg"],
            captured.Files.OrderBy(item => item.Position).Select(item => item.SourceId));
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
    }

    private Task<WhatsAppAssistantScenario> CreateFilesHostAsync(ConversationalLoadRecordSink sink, WhatsAppDocumentProbe probe) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(new PhotosConversationOwner()));
            services.Replace(ServiceDescriptor.Singleton<IPrivateFileStore>(probe));
            services.Replace(ServiceDescriptor.Singleton<IWhatsAppMediaClient>(probe));
        }));

    private static async Task<string> ReceivePhotoAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact person, WhatsAppDocumentProbe probe)
    {
        var contact = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .SingleAsync(row => row.Id == person.ContactId, Ct));
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: [MetaWebhook.Image(waMessageId, contact.WaId, contact.UserIdentifier, host.Clock.GetUtcNow().UtcDateTime, caption: null,
                sha256: Convert.ToBase64String(SHA256.HashData(probe.Bytes)))]);
        using var client = host.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return waMessageId;
    }

    // An 8×8 gray JPEG: the owner's reader takes it as a photo.
    private static byte[] Jpeg()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray();
    }

    // The form of the load with «Qué pasó» answered and «Fotos», up to three photos, as Formularios reads it.
    private sealed class PhotosConversationOwner : IStructuredConversationProposalSource
    {
        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            var answers = new Dictionary<string, string>(request.Answers, StringComparer.Ordinal);
            var reason = new StructuredConversationQuestion(ReasonField, "shortText", "Qué pasó", null, true, 600, null, null, null, answers.GetValueOrDefault("motivo"));
            var photos = new StructuredConversationQuestion(PhotosField, "photo", "Fotos", null, false, null, null, 0, 3,
                Files: request.Files.GetValueOrDefault(PhotosField));
            return Task.FromResult<StructuredConversationProposal?>(new(new("Reporte de incidencia", [reason, photos]), answers,
            [
                new(ReasonField, "motivo", "shortText", "Qué pasó", null, true, answers.GetValueOrDefault("motivo"), false, false, null),
                new(PhotosField, "fotos", "photo", "Fotos", null, false, null, false, false, null),
            ], []));
        }
    }
}
