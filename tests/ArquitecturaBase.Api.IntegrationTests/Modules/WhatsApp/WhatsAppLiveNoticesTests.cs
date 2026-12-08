using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.LiveNotices;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppLiveNoticesTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTime Now => MetaWebhook.TruncatedToSeconds(factory.Clock.GetUtcNow().UtcDateTime);

    [Fact]
    public async Task Inbound_webhook_mark_read_outbound_send_and_delivery_status_emit_whatsapp_chat_only_to_permitted_operators()
    {
        var operatorWithRead = await CreateOperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var operatorWithoutRead = await CreateOperatorAsync(WhatsAppPermissions.ConfigureAssistant);

        using var permittedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var unpermittedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var client = factory.CreateClient();
        using var permittedRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", operatorWithRead), HttpCompletionOption.ResponseHeadersRead, permittedCts.Token);
        using var unpermittedRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", operatorWithoutRead), HttpCompletionOption.ResponseHeadersRead, unpermittedCts.Token);

        await using var permittedReader = await SseStreamReader.OpenAsync(permittedRes, Ct, permittedCts);
        await using var unpermittedReader = await SseStreamReader.OpenAsync(unpermittedRes, Ct, unpermittedCts);
        Assert.Equal("ready", (await permittedReader.ReadNextEventAsync(Ct)).Event);
        Assert.Equal("ready", (await unpermittedReader.ReadNextEventAsync(Ct)).Event);

        // 1. Mensaje entrante por webhook.
        var phone = MetaWebhook.UniqueWaId();
        var bsuid = MetaWebhook.UniqueBsuid();
        var inboundPayload = MetaWebhook.Build(
            contacts: [MetaWebhook.Contact(phone, bsuid, "Cliente SSE")],
            messages: [MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), phone, bsuid, Now, "Hola por SSE")]);
        await PostWebhookAsync(client, inboundPayload);

        var contactId = await factory.ExecuteDbContextAsync(db =>
            db.Set<WhatsAppContact>().Where(contact => contact.WaId == phone).Select(contact => contact.Id).SingleAsync(Ct));

        await AssertNextChatNoticeAsync(permittedReader, contactId);

        // 2. Marcar como leído.
        using var readResponse = await client.SendAsync(
            HttpMethod.Put,
            $"/api/whatsapp/chats/{contactId}/read",
            JsonContent.Create(new { throughSequence = 1 }),
            userId: operatorWithRead.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.NoContent, readResponse.StatusCode);
        await AssertNextChatNoticeAsync(permittedReader, contactId);

        // 3. Encolar respuesta manual del operador.
        using var sentResponse = await client.SendAsync(
            HttpMethod.Post,
            $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Respuesta en vivo" }),
            userId: operatorWithRead.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.Accepted, sentResponse.StatusCode);
        var operationId = (await sentResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        await AssertNextChatNoticeAsync(permittedReader, contactId);

        // 4. Confirmar salida a Meta y recibir estado "delivered".
        var reserved = await factory.ExecuteScopeAsync(async services =>
            (await services.GetRequiredService<IWhatsAppChatDispatchService>().ReserveAsync(contactId, Ct)).Value.Operation);
        Assert.NotNull(reserved);
        await AssertNextChatNoticeAsync(permittedReader, contactId);

        var waMessageId = MetaWebhook.UniqueWaMessageId();
        await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IWhatsAppChatDispatchService>()
                .CompleteAsync(contactId, operationId, waMessageId, uncertain: false, Ct));
        await AssertNextChatNoticeAsync(permittedReader, contactId);

        await PostWebhookAsync(client, MetaWebhook.Build(statuses: [MetaWebhook.Status(waMessageId, "delivered", Now.AddSeconds(1))]));
        await AssertNextChatNoticeAsync(permittedReader, contactId);

        // El operador sin whatsapp.read nunca recibió ningún whatsapp.chat: al desactivarlo su stream cierra limpio sin avisos previos.
        await factory.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<IUserRepository>().SetActiveAsync(operatorWithoutRead, isActive: false, Ct);
        });
        Assert.Null(await unpermittedReader.TryReadNextEventAsync(Ct));
    }

    [Fact]
    public async Task Audio_transcription_and_manual_assistant_completion_emit_whatsapp_chat_and_rollback_emits_nothing()
    {
        var operatorId = await CreateOperatorAsync(WhatsAppPermissions.Read);
        var (contactId, messageId) = await AddStoredAudioAsync(Now);

        using var sseCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var client = factory.CreateClient();
        using var sseRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", operatorId), HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        await using var reader = await SseStreamReader.OpenAsync(sseRes, Ct, sseCts);
        Assert.Equal("ready", (await reader.ReadNextEventAsync(Ct)).Event);

        // 1. Pedir transcripción del audio.
        using var accepted = await client.SendAsync(
            HttpMethod.Post,
            $"/api/whatsapp/chats/{contactId}/messages/{messageId}/audio-transcription",
            userId: operatorId.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        await AssertNextChatNoticeAsync(reader, contactId);

        // 2. Completar transcripción del audio.
        await factory.InTransactionAsync(async services =>
        {
            var message = await services.GetRequiredService<ApplicationDbContext>()
                .Set<WhatsAppMessage>()
                .SingleAsync(item => item.Id == messageId, Ct);
            Assert.True(message.CompleteAudio(message.AudioRequestId!.Value, "Texto transcripto del audio.", Now).IsSuccess);
        });
        await AssertNextChatNoticeAsync(reader, contactId);

        // 3. Rollback de cierre de operación Manual de IA: no emite ningún aviso.
        var rolledBackContactId = Guid.CreateVersion7();
        await using (var rollbackScope = factory.Services.CreateAsyncScope())
        {
            var uow = rollbackScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var signals = rollbackScope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>();
            var failed = await uow.ExecuteInTransactionAsync(async token =>
            {
                foreach (var signal in signals)
                {
                    await signal.NotifyAsync("whatsapp-manual", Guid.CreateVersion7(), rolledBackContactId, token);
                }

                return Result.Failure(UserErrors.NotFound);
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(failed.IsFailure);
        }

        // 4. Commit de cierre de operación Manual de IA: emite whatsapp.chat con el contactId confirmado.
        await using (var commitScope = factory.Services.CreateAsyncScope())
        {
            var uow = commitScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var signals = commitScope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>();
            var succeeded = await uow.ExecuteInTransactionAsync(async token =>
            {
                foreach (var signal in signals)
                {
                    await signal.NotifyAsync("whatsapp-manual", Guid.CreateVersion7(), contactId, token);
                }

                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(succeeded.IsSuccess);
        }

        await AssertNextChatNoticeAsync(reader, contactId);
    }

    private static async Task AssertNextChatNoticeAsync(SseStreamReader reader, Guid expectedContactId)
    {
        var evt = await reader.ReadNextEventAsync(Ct);
        Assert.Equal("notice", evt.Event);
        using var doc = JsonDocument.Parse(evt.Data);
        Assert.Equal(WhatsAppLiveNotices.Chat, doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(expectedContactId, doc.RootElement.GetProperty("id").GetGuid());
    }

    private static HttpRequestMessage AuthenticatedGet(string url, Guid userId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, UriKind.Relative));
        request.Headers.Add(TestAuthHandler.UserIdHeader, userId.ToString("D", CultureInfo.InvariantCulture));
        return request;
    }

    private static async Task PostWebhookAsync(HttpClient client, byte[] body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/webhooks/whatsapp", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<(Guid ContactId, Guid MessageId)> AddStoredAudioAsync(DateTime occurred) =>
        factory.InTransactionAsync(async services =>
        {
            var bytes = new byte[47];
            "OggS"u8.CopyTo(bytes);
            bytes[26] = 1;
            bytes[27] = 19;
            "OpusHead"u8.CopyTo(bytes.AsSpan(28));
            bytes[36] = 1;
            bytes[37] = 1;

            var db = services.GetRequiredService<ApplicationDbContext>();
            var contact = WhatsAppContact.Create(MetaWebhook.UniqueWaId(), null, "Audio SSE", occurred);
            var message = WhatsAppMessage.Inbound(contact.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Audio, null, null, occurred);
            message.SetAudioDescriptor("12345", "audio/ogg; codecs=opus", Convert.ToHexStringLower(SHA256.HashData(bytes)));
            message.Classify(WhatsAppMessagePurpose.Business);
            message.SetInboundSequence(1);
            message.StoreAudio($"whatsapp/audio/{message.Id:N}.ogg", bytes.Length);
            db.AddRange(contact, message);
            await Task.CompletedTask;
            return (contact.Id, message.Id);
        });

    private Task<Guid> CreateOperatorAsync(params string[] permissions) =>
        factory.InTransactionAsync(async services =>
        {
            var roleName = "wa-sse-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(
                Email.Create(roleName + "@example.com").Value,
                null,
                false,
                "Operador WA SSE",
                "es",
                Ct);
            await users.SetRolesAsync(user.Id, [roleName], Ct);
            return user.Id;
        });
}
