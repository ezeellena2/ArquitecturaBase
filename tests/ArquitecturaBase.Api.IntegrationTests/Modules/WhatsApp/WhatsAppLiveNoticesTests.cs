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
    public async Task An_inbound_message_reaches_every_permitted_operator_a_read_only_its_reader_and_sends_and_delivery_states_only_the_thread()
    {
        var reader = await CreateOperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var colleague = await CreateOperatorAsync(WhatsAppPermissions.Read);
        var operatorWithoutRead = await CreateOperatorAsync(WhatsAppPermissions.ConfigureAssistant);

        using var readerCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var colleagueCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var unpermittedCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var client = factory.CreateClient();
        using var readerRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", reader), HttpCompletionOption.ResponseHeadersRead, readerCts.Token);
        using var colleagueRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", colleague), HttpCompletionOption.ResponseHeadersRead, colleagueCts.Token);
        using var unpermittedRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", operatorWithoutRead), HttpCompletionOption.ResponseHeadersRead, unpermittedCts.Token);

        await using var readerStream = await SseStreamReader.OpenAsync(readerRes, Ct, readerCts);
        await using var colleagueStream = await SseStreamReader.OpenAsync(colleagueRes, Ct, colleagueCts);
        await using var unpermittedStream = await SseStreamReader.OpenAsync(unpermittedRes, Ct, unpermittedCts);
        Assert.Equal("ready", (await readerStream.ReadNextEventAsync(Ct)).Event);
        Assert.Equal("ready", (await colleagueStream.ReadNextEventAsync(Ct)).Event);
        Assert.Equal("ready", (await unpermittedStream.ReadNextEventAsync(Ct)).Event);

        // 1. An inbound message changes the conversation's row in the inbox: every operator with whatsapp.read hears it.
        var phone = MetaWebhook.UniqueWaId();
        var bsuid = MetaWebhook.UniqueBsuid();
        var inboundPayload = MetaWebhook.Build(
            contacts: [MetaWebhook.Contact(phone, bsuid, "Cliente SSE")],
            messages: [MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), phone, bsuid, Now, "Hola por SSE")]);
        await PostWebhookAsync(client, inboundPayload);

        var contactId = await factory.ExecuteDbContextAsync(db =>
            db.Set<WhatsAppContact>().Where(contact => contact.WaId == phone).Select(contact => contact.Id).SingleAsync(Ct));

        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.Chat, contactId);
        await AssertNextNoticeAsync(colleagueStream, WhatsAppLiveNotices.Chat, contactId);

        // 2. A read changes only the unread count of whoever read: nobody else hears it.
        using var readResponse = await client.SendAsync(
            HttpMethod.Put,
            $"/api/whatsapp/chats/{contactId}/read",
            JsonContent.Create(new { throughSequence = 1 }),
            userId: reader.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.NoContent, readResponse.StatusCode);
        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.ReadState, contactId);

        // 3. A queued reply and the start of its send are the conversation's content: only the open thread reads again.
        using var sentResponse = await client.SendAsync(
            HttpMethod.Post,
            $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Respuesta en vivo" }),
            userId: reader.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.Accepted, sentResponse.StatusCode);
        var operationId = (await sentResponse.ReadJsonAsync()).GetProperty("id").GetGuid();
        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.Thread, contactId);
        // The colleague's next notice is this one: the read never reached them.
        await AssertNextNoticeAsync(colleagueStream, WhatsAppLiveNotices.Thread, contactId);

        var reserved = await factory.ExecuteScopeAsync(async services =>
            (await services.GetRequiredService<IWhatsAppChatDispatchService>().ReserveAsync(contactId, Ct)).Value.Operation);
        Assert.NotNull(reserved);
        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.Thread, contactId);
        await AssertNextNoticeAsync(colleagueStream, WhatsAppLiveNotices.Thread, contactId);

        // 4. What went out is the conversation's newest message: its row in the inbox changes for everyone.
        var waMessageId = MetaWebhook.UniqueWaMessageId();
        await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IWhatsAppChatDispatchService>()
                .CompleteAsync(contactId, operationId, waMessageId, uncertain: false, Ct));
        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.Chat, contactId);
        await AssertNextNoticeAsync(colleagueStream, WhatsAppLiveNotices.Chat, contactId);

        // 5. Meta's delivery state is shown only in the thread.
        await PostWebhookAsync(client, MetaWebhook.Build(statuses: [MetaWebhook.Status(waMessageId, "delivered", Now.AddSeconds(1))]));
        await AssertNextNoticeAsync(readerStream, WhatsAppLiveNotices.Thread, contactId);
        await AssertNextNoticeAsync(colleagueStream, WhatsAppLiveNotices.Thread, contactId);

        // The operator without whatsapp.read never heard any of them: deactivating them closes the stream with nothing before.
        await factory.InTransactionAsync(async services =>
        {
            await services.GetRequiredService<IUserRepository>().SetActiveAsync(operatorWithoutRead, isActive: false, Ct);
        });
        Assert.Null(await unpermittedStream.TryReadNextEventAsync(Ct));
    }

    [Fact]
    public async Task A_message_whose_inbox_preview_changes_reaches_every_permitted_operator()
    {
        var operatorId = await CreateOperatorAsync(WhatsAppPermissions.Read);
        var (contactId, messageId) = await AddStoredAudioAsync(Now);

        using var sseCts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var client = factory.CreateClient();
        using var sseRes = await client.SendAsync(AuthenticatedGet("/api/live-notices", operatorId), HttpCompletionOption.ResponseHeadersRead, sseCts.Token);
        await using var reader = await SseStreamReader.OpenAsync(sseRes, Ct, sseCts);
        Assert.Equal("ready", (await reader.ReadNextEventAsync(Ct)).Event);

        // Classifying the newest message as an access message hides it from the inbox's preview: the row changes, not only
        // the thread (its delivery state, which the preview never reads, reaches only the thread).
        await ChangeMessageAsync(messageId, message => message.Classify(WhatsAppMessagePurpose.Access, WhatsAppAccessEventKind.SignInCode));
        await AssertNextNoticeAsync(reader, WhatsAppLiveNotices.Chat, contactId);
    }

    [Fact]
    public async Task An_audio_transcription_request_and_a_manual_assistant_completion_refresh_only_the_thread_and_rollback_emits_nothing()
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
        await AssertNextNoticeAsync(reader, WhatsAppLiveNotices.Thread, contactId);

        // 2. Completar transcripción del audio.
        await factory.InTransactionAsync(async services =>
        {
            var message = await services.GetRequiredService<ApplicationDbContext>()
                .Set<WhatsAppMessage>()
                .SingleAsync(item => item.Id == messageId, Ct);
            Assert.True(message.CompleteAudio(message.AudioRequestId!.Value, "Texto transcripto del audio.", Now).IsSuccess);
        });
        // Completing writes the message's text, a column the inbox's preview reads: the rule goes by column, so it reaches the inbox.
        await AssertNextNoticeAsync(reader, WhatsAppLiveNotices.Chat, contactId);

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

        // 4. Commit de cierre de operación Manual de IA: emite whatsapp.thread con el contactId confirmado.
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

        await AssertNextNoticeAsync(reader, WhatsAppLiveNotices.Thread, contactId);
    }

    private static async Task AssertNextNoticeAsync(SseStreamReader reader, string expectedType, Guid expectedContactId)
    {
        var evt = await reader.ReadNextEventAsync(Ct);
        Assert.Equal("notice", evt.Event);
        using var doc = JsonDocument.Parse(evt.Data);
        Assert.Equal(expectedType, doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(expectedContactId, doc.RootElement.GetProperty("id").GetGuid());
    }

    private Task ChangeMessageAsync(Guid messageId, Action<WhatsAppMessage> change) =>
        factory.InTransactionAsync(async services =>
        {
            var message = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>()
                .SingleAsync(item => item.Id == messageId, Ct);
            change(message);
        });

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
