using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppChatTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private DateTime Now => MetaWebhook.TruncatedToSeconds(factory.Clock.GetUtcNow().UtcDateTime);

    [Fact]
    public async Task The_first_inbox_page_of_ten_thousand_contacts_reads_one_page_by_index_without_counting_them()
    {
        var now = Now;
        var actor = await OperatorAsync(WhatsAppPermissions.Read);
        var contact = WhatsAppContact.Create("5491100000001", null, "Index sample", now);
        var providerId = MetaWebhook.UniqueWaMessageId();
        await factory.ExecuteScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Add(contact);
            for (var index = 1; index < 10_000; index++)
                db.Add(WhatsAppContact.Create("5491100000002", null, "Older contact", now.AddSeconds(-index)));
            for (var index = 0; index < 2_000; index++)
            {
                var outgoing = WhatsAppOutgoingMessage.Create(actor, contact.Id, Guid.NewGuid(), "Message", now);
                outgoing.Start(now);
                outgoing.Accept(index == 0 ? providerId : MetaWebhook.UniqueWaMessageId());
                db.Add(outgoing);
            }
            await db.SaveChangesAsync(Ct);

            CapturedSqlCommand pageCommand;
            using (var sql = factory.CaptureSqlCommands())
            {
                var rows = await services.GetRequiredService<IWhatsAppChatReader>()
                    .ListChatsAsync(new ListWhatsAppChatsRequest { Page = 1, PageSize = 20 }, actor, Ct);
                // A2 (2026-12-12): the page alone, without a count of every contact; one row more says another page follows.
                Assert.Equal(21, rows.Count);
                pageCommand = Assert.Single(sql.Commands);
            }
            await ExplainPlanAssert.AssertNoSeqScanAsync(db, pageCommand, "WhatsAppContacts", Ct);
            await AssertReadsAtMostAsync(db, pageCommand, "WhatsAppContacts", 21);
            await ExplainPlanAssert.AssertNoSeqScanOnTableAsync(db, db.Set<WhatsAppOutgoingMessage>().AsNoTracking()
                .Where(item => item.ContactId == contact.Id && item.WaMessageId == providerId).Select(item => item.Id), "WhatsAppOutgoingMessages", Ct);
            await transaction.RollbackAsync(Ct);
            return true;
        });
    }

    [Fact]
    public async Task An_inbox_page_says_whether_another_follows_in_two_sql_commands_without_counting_the_contacts()
    {
        var actor = await OperatorAsync(WhatsAppPermissions.Read);
        var token = Guid.NewGuid().ToString("N")[..12];
        // Older than any other test's contacts, so they never move another test's first page.
        var since = new DateTime(2001, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            for (var index = 0; index < 21; index++)
                db.Add(WhatsAppContact.Create(MetaWebhook.UniqueWaId(), null, $"Paginado {token} {index:00}", since.AddMinutes(index)));
            await Task.CompletedTask;
        });
        using var client = factory.CreateClient();
        var route = $"/api/whatsapp/chats?search={token}&pageSize=20";
        using (var warm = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString()))
            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        using var sql = factory.CaptureSqlCommands();
        using var first = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        sql.AssertMaxCommands(2);
        Assert.DoesNotContain(sql.Commands, command => System.Text.RegularExpressions.Regex.IsMatch(command.CommandText, @"^\s*SELECT\s+count\(",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        var page = await first.ReadJsonAsync();
        Assert.Equal(["hasNext", "items", "page", "pageSize"], page.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(20, page.GetProperty("items").GetArrayLength());
        Assert.True(page.GetProperty("hasNext").GetBoolean());

        using var second = await client.SendAsync(HttpMethod.Get, route + "&page=2", userId: actor.ToString());
        var last = await second.ReadJsonAsync();
        Assert.Equal($"Paginado {token} 00", Assert.Single(last.GetProperty("items").EnumerateArray()).GetProperty("profileName").GetString());
        Assert.False(last.GetProperty("hasNext").GetBoolean());
    }

    [Fact]
    public async Task A_warm_thread_refresh_uses_at_most_six_sql_commands()
    {
        var (contactId, _) = await ReceiveAsync();
        var actor = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        using var client = factory.CreateClient();
        var route = $"/api/whatsapp/chats/{contactId}/messages";
        using var warm = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, warm.StatusCode);

        using var sql = factory.CaptureSqlCommands();
        using var refreshed = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        sql.AssertMaxCommands(6);
    }

    [Fact]
    public async Task Reading_is_per_operator_and_replayed_webhooks_do_not_increment_unread()
    {
        var (contactId, payload) = await ReceiveAsync();
        var first = await OperatorAsync(WhatsAppPermissions.Read);
        var second = await OperatorAsync(WhatsAppPermissions.Read);
        using var client = factory.CreateClient();
        using var thread = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: first.ToString());
        Assert.Equal(HttpStatusCode.OK, thread.StatusCode);
        Assert.Equal(1, (await thread.ReadJsonAsync()).GetProperty("contact").GetProperty("unreadCount").GetInt32());
        using var read = await client.SendAsync(HttpMethod.Put, $"/api/whatsapp/chats/{contactId}/read",
            JsonContent.Create(new { throughSequence = 1 }), userId: first.ToString());
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        await PostWebhookAsync(payload);
        using var after = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: first.ToString());
        using var other = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: second.ToString());
        Assert.Equal(0, (await after.ReadJsonAsync()).GetProperty("contact").GetProperty("unreadCount").GetInt32());
        Assert.Equal(1, (await other.ReadJsonAsync()).GetProperty("contact").GetProperty("unreadCount").GetInt32());
        // «Sin leer» is per operator too: the conversation is unread only for whoever did not read it.
        var phone = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppContact>().Where(contact => contact.Id == contactId).Select(contact => contact.WaId).SingleAsync(Ct));
        var unread = $"/api/whatsapp/chats?unreadOnly=true&search={phone}";
        using var secondList = await client.SendAsync(HttpMethod.Get, unread, userId: second.ToString());
        using var firstList = await client.SendAsync(HttpMethod.Get, unread, userId: first.ToString());
        Assert.Equal(HttpStatusCode.OK, secondList.StatusCode);
        Assert.Equal(contactId, Assert.Single((await secondList.ReadJsonAsync()).GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());
        Assert.Empty((await firstList.ReadJsonAsync()).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Manual_reply_is_durable_idempotent_and_applies_a_receipt_that_arrived_before_completion()
    {
        var (contactId, _) = await ReceiveAsync();
        var actor = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send, WhatsAppPermissions.ConfigureAssistant);
        using var client = factory.CreateClient();
        using var mode = await client.SendAsync(HttpMethod.Put, $"/api/whatsapp/chats/{contactId}/mode",
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, mode.StatusCode);
        var requestId = Guid.NewGuid();
        var route = $"/api/whatsapp/chats/{contactId}/messages";
        using var sent = await client.SendAsync(HttpMethod.Post, route, JsonContent.Create(new { requestId, body = "Respuesta del operador" }), userId: actor.ToString());
        using var repeated = await client.SendAsync(HttpMethod.Post, route, JsonContent.Create(new { requestId, body = "Respuesta del operador" }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        var operationId = (await sent.ReadJsonAsync()).GetProperty("id").GetGuid();
        Assert.Equal(operationId, (await repeated.ReadJsonAsync()).GetProperty("id").GetGuid());
        var reserved = await factory.ExecuteScopeAsync(async services =>
            (await services.GetRequiredService<IWhatsAppChatDispatchService>().ReserveAsync(contactId, Ct)).Value.Operation);
        Assert.NotNull(reserved);
        Assert.Equal(operationId, reserved.Id);
        var waId = MetaWebhook.UniqueWaMessageId();
        await PostWebhookAsync(MetaWebhook.Build(statuses: [MetaWebhook.Status(waId, "delivered", Now.AddSeconds(1))]));
        await factory.ExecuteScopeAsync(services => services.GetRequiredService<IWhatsAppChatDispatchService>()
            .CompleteAsync(contactId, operationId, waId, uncertain: false, Ct));
        using var history = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var messages = (await history.ReadJsonAsync()).GetProperty("messages").EnumerateArray().ToArray();
        var outbound = Assert.Single(messages, item => item.GetProperty("direction").GetString() == "Outbound");
        Assert.Equal("Delivered", outbound.GetProperty("status").GetString());
        Assert.Equal(actor, outbound.GetProperty("operatorUserId").GetGuid());
    }

    [Fact]
    public async Task Permissions_and_mode_conflicts_are_enforced_by_the_api()
    {
        var (contactId, _) = await ReceiveAsync();
        var reader = await OperatorAsync(WhatsAppPermissions.Read);
        var sender = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var senderOnly = await OperatorAsync(WhatsAppPermissions.Send);
        var configureOnly = await OperatorAsync(WhatsAppPermissions.ConfigureAssistant);
        var legacyManager = await OperatorAsync("whatsapp.manage");
        using var client = factory.CreateClient();
        var route = $"/api/whatsapp/chats/{contactId}/messages";
        var modeRoute = $"/api/whatsapp/chats/{contactId}/mode";
        using var anonymous = await client.SendAsync(HttpMethod.Put, modeRoute, JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var denied = await client.SendAsync(HttpMethod.Post, route,
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Hola" }), userId: reader.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var cannotStop = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: reader.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, cannotStop.StatusCode);
        using var retiredPermission = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: legacyManager.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, retiredPermission.StatusCode);
        using var cannotEnable = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Assistant", expectedRevision = 0 }), userId: senderOnly.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, cannotEnable.StatusCode);
        using var retiredMode = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Bot", expectedRevision = 0 }), userId: configureOnly.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, retiredMode.StatusCode);
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>();
            (await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct)).ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        });
        using var assistant = await client.SendAsync(HttpMethod.Post, route,
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Hola" }), userId: sender.ToString());
        Assert.Equal(HttpStatusCode.Conflict, assistant.StatusCode);
        Assert.Equal(WhatsAppChatErrors.ManualRequiredCode, (await assistant.ReadJsonAsync()).GetProperty("code").GetString());
        using var stale = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: senderOnly.ToString());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var taken = await client.SendAsync(HttpMethod.Put, modeRoute,
            JsonContent.Create(new { mode = "Manual", expectedRevision = 1 }), userId: senderOnly.ToString());
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        var changed = await taken.ReadJsonAsync();
        Assert.Equal("Manual", changed.GetProperty("mode").GetString());
        Assert.Equal(2, changed.GetProperty("modeRevision").GetInt64());
        Assert.False(changed.GetProperty("assistantSendInProgress").GetBoolean());
    }

    [Fact]
    public async Task Expired_sending_becomes_uncertain_and_reviewing_it_by_request_does_not_send_it_again()
    {
        var (contactId, _) = await ReceiveAsync();
        var actor = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send, WhatsAppPermissions.ConfigureAssistant);
        using var client = factory.CreateClient();
        using var mode = await client.SendAsync(HttpMethod.Put, $"/api/whatsapp/chats/{contactId}/mode",
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, mode.StatusCode);
        var modeReceipt = await mode.ReadJsonAsync();
        Assert.Equal("Manual", modeReceipt.GetProperty("mode").GetString());
        Assert.Equal(0, modeReceipt.GetProperty("modeRevision").GetInt64());
        Assert.False(modeReceipt.GetProperty("assistantSendInProgress").GetBoolean());
        var requestId = Guid.NewGuid();
        using var sent = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId, body = "Respuesta sin confirmar" }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var id = (await sent.ReadJsonAsync()).GetProperty("id").GetGuid();
        // The send started and its outcome never came back, without taking another test's row from the shared queue.
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "WhatsAppOutgoingMessages" SET "State" = 'Sending', "StartedAtUtc" = {Now.AddMinutes(-3)} WHERE "Id" = {id}""", Ct);
        });
        await factory.ExecuteScopeAsync(services => services.GetRequiredService<IWhatsAppChatDispatchService>().RecoverExpiredAsync(contactId, Ct));
        using var outcome = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/outgoing/{requestId}", userId: actor.ToString());
        Assert.Equal("Uncertain", (await outcome.ReadJsonAsync()).GetProperty("state").GetString());
        using var review = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing/{requestId}/review", userId: actor.ToString());
        Assert.Equal(HttpStatusCode.NoContent, review.StatusCode);
        // Reviewing does not queue it again: it stays reviewed, out of the queue.
        Assert.Equal(WhatsAppOutgoingMessageState.Reviewed, await factory.ExecuteDbContextAsync(db =>
            db.Set<WhatsAppOutgoingMessage>().Where(item => item.Id == id).Select(item => item.State).SingleAsync(Ct)));
    }

    // H2: Ana's send is uncertain and she ends her shift; Beto, who can send too, reviews it by its id and the chat goes on. The row
    // keeps who and when, the thread shows it, and the query by requestId is still Ana's.
    [Fact]
    public async Task Another_operator_who_can_send_reviews_an_uncertain_send_by_its_id()
    {
        var (contactId, _) = await ReceiveAsync();
        var ana = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send, WhatsAppPermissions.ConfigureAssistant);
        var beto = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var reader = await OperatorAsync(WhatsAppPermissions.Read);
        using var client = factory.CreateClient();
        using (var mode = await client.SendAsync(HttpMethod.Put, $"/api/whatsapp/chats/{contactId}/mode",
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: ana.ToString())) Assert.Equal(HttpStatusCode.OK, mode.StatusCode);
        var requestId = Guid.NewGuid();
        using var sent = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId, body = "Respuesta de Ana sin confirmar" }), userId: ana.ToString());
        var id = (await sent.ReadJsonAsync()).GetProperty("id").GetGuid();
        // Ana's send started and the outcome never came back, without taking another test's row from the shared queue.
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "WhatsAppOutgoingMessages" SET "State" = 'Sending', "StartedAtUtc" = {Now.AddMinutes(-3)} WHERE "Id" = {id}""", Ct);
        });
        await factory.ExecuteScopeAsync(services => services.GetRequiredService<IWhatsAppChatDispatchService>().RecoverExpiredAsync(contactId, Ct));
        using var blocked = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId = Guid.NewGuid(), body = "Beto quiere responder" }), userId: beto.ToString());
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        using var byRequest = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing/{requestId}/review", userId: beto.ToString());
        using var forbidden = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing-messages/{id}/review", userId: reader.ToString());
        using var elsewhere = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{Guid.NewGuid()}/outgoing-messages/{id}/review", userId: beto.ToString());
        // Neither another real chat nor a send of this chat that is not an operator's: the assistant's has its own way.
        var (otherContactId, _) = await ReceiveAsync();
        using var otherChat = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{otherContactId}/outgoing-messages/{id}/review", userId: beto.ToString());
        var assistantId = await UncertainAssistantSendAsync(contactId, ana);
        using var assistant = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing-messages/{assistantId}/review", userId: beto.ToString());
        using var review = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing-messages/{id}/review", userId: beto.ToString());
        using var again = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/outgoing-messages/{id}/review", userId: beto.ToString());

        Assert.Equal(HttpStatusCode.NotFound, byRequest.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherChat.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, assistant.StatusCode);
        Assert.Equal(WhatsAppOutgoingMessageState.Uncertain, await factory.ExecuteDbContextAsync(db =>
            db.Set<WhatsAppOutgoingMessage>().Where(item => item.Id == assistantId).Select(item => item.State).SingleAsync(Ct)));
        Assert.Equal(HttpStatusCode.NoContent, review.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        using var thread = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: ana.ToString());
        var reviewed = (await thread.ReadJsonAsync()).GetProperty("outgoing").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);
        Assert.Equal(("Reviewed", beto), (reviewed.GetProperty("state").GetString(), reviewed.GetProperty("reviewedByUserId").GetGuid()));
        Assert.Equal(Now, reviewed.GetProperty("reviewedAtUtc").GetDateTime(), TimeSpan.FromMinutes(5));
        using var outcome = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/outgoing/{requestId}", userId: beto.ToString());
        Assert.Equal(HttpStatusCode.NotFound, outcome.StatusCode);
        // The chat goes on: nothing blocks a reply anymore (without queuing one that another test's worker would take).
        Assert.False(await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IWhatsAppConversationRepository>().ExistsUnresolvedOutgoingAsync(contactId, Ct)));
    }

    // H9: a send that failed says why in the thread, one stable code per kind of refusal, so the operator knows which to repeat.
    [Fact]
    public async Task A_failed_send_says_why_in_the_thread()
    {
        var (contactId, _) = await ReceiveAsync();
        var ana = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var failedId = await factory.InTransactionAsync(services =>
        {
            var outgoing = WhatsAppOutgoingMessage.Create(ana, contactId, Guid.NewGuid(), "Un mensaje que no salió", Now);
            outgoing.Start(Now);
            outgoing.Fail(WhatsAppSendErrors.Undeliverable.Code);
            services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>().Add(outgoing);
            return Task.FromResult(outgoing.Id);
        });
        using var client = factory.CreateClient();

        using var thread = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: ana.ToString());

        var failed = (await thread.ReadJsonAsync()).GetProperty("outgoing").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == failedId);
        Assert.Equal(("Failed", "WhatsApp.Send.Undeliverable"), (failed.GetProperty("state").GetString(), failed.GetProperty("failureCode").GetString()));
    }

    // H9: Meta accepted the send and later said in its status that it failed (131026): the message says why too.
    [Fact]
    public async Task A_send_that_meta_failed_later_says_why_in_the_thread()
    {
        var (contactId, _) = await ReceiveAsync();
        var ana = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send);
        var wamid = MetaWebhook.UniqueWaMessageId();
        var waId = await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>();
            var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
            db.Add(WhatsAppMessage.Outbound(contactId, wamid, WhatsAppMessageKind.Text, "Un mensaje que Meta no entregó", Now));
            return contact.WaId!;
        });
        using var client = factory.CreateClient();
        await WhatsAppTestConversation.PostStatusAsync(client, wamid, "failed", MetaWebhook.TruncatedToSeconds(Now), PhoneNumber.Create("+" + waId).Value, 131026);

        using var thread = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/messages", userId: ana.ToString());

        var failed = (await thread.ReadJsonAsync()).GetProperty("messages").EnumerateArray().Single(item => item.GetProperty("direction").GetString() == "Outbound");
        Assert.Equal(("Failed", 131026, "WhatsApp.Send.Undeliverable"),
            (failed.GetProperty("status").GetString(), failed.GetProperty("errorCode").GetInt32(), failed.GetProperty("failureCode").GetString()));
    }

    // An assistant send of the chat that stayed uncertain, by the domain's own steps (H2).
    private async Task<Guid> UncertainAssistantSendAsync(Guid contactId, Guid subjectUserId)
    {
        var id = Guid.Empty;
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<Infrastructure.Persistence.ApplicationDbContext>();
            var contact = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct);
            var outgoing = WhatsAppOutgoingMessage.CreateAssistantText(subjectUserId, contact.Id, Guid.NewGuid(), "Respuesta del asistente sin confirmar",
                Now, contact.LinkRevision, contact.WaId!, contact.ModeRevision);
            Assert.True(outgoing.MarkAssistantMessageEffect(outgoing.ReserveAssistant(Now), Now));
            outgoing.RecoverExpiredAssistant();
            db.Add(outgoing);
            id = outgoing.Id;
        });
        return id;
    }

    [Fact]
    public async Task Business_processing_does_not_reply_and_the_worker_sends_the_operator_reply_once()
    {
        var (contactId, _) = await ReceiveAsync();
        var actor = await OperatorAsync(WhatsAppPermissions.Read, WhatsAppPermissions.Send, WhatsAppPermissions.ConfigureAssistant);
        var providerId = MetaWebhook.UniqueWaMessageId();
        var meta = new FakeMetaHandler(_ => FakeMetaHandler.Success(providerId));
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => meta)));
        using var client = host.CreateClient();
        using var mode = await client.SendAsync(HttpMethod.Put, $"/api/whatsapp/chats/{contactId}/mode",
            JsonContent.Create(new { mode = "Manual", expectedRevision = 0 }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, mode.StatusCode);
        var modeReceipt = await mode.ReadJsonAsync();
        Assert.Equal("Manual", modeReceipt.GetProperty("mode").GetString());
        Assert.Equal(0, modeReceipt.GetProperty("modeRevision").GetInt64());
        Assert.False(modeReceipt.GetProperty("assistantSendInProgress").GetBoolean());
        await host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        var processed = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>().Where(message => message.ContactId == contactId).SingleAsync(Ct));
        Assert.NotNull(processed.ProcessedAtUtc);
        var requestId = Guid.NewGuid();
        using var sent = await client.SendAsync(HttpMethod.Post, $"/api/whatsapp/chats/{contactId}/messages",
            JsonContent.Create(new { requestId, body = "Respuesta para el cliente" }), userId: actor.ToString());
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);
        var worker = new WhatsAppOutgoingDriver(host.Services);
        await worker.ProcessNextAsync(Ct);
        await worker.ProcessNextAsync(Ct);
        Assert.Equal(1, meta.Calls);
        using var outcome = await client.SendAsync(HttpMethod.Get, $"/api/whatsapp/chats/{contactId}/outgoing/{requestId}", userId: actor.ToString());
        Assert.Equal("Accepted", (await outcome.ReadJsonAsync()).GetProperty("state").GetString());
        Assert.Equal(1, await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppMessage>().CountAsync(message => message.WaMessageId == providerId, Ct)));
    }

    [Fact]
    public async Task History_cursor_keeps_messages_with_identical_timestamps_without_overlap()
    {
        var (contactId, _) = await ReceiveAsync();
        var contact = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contactId, Ct));
        await PostWebhookAsync(MetaWebhook.Build(contacts: [MetaWebhook.Contact(contact.WaId, contact.UserIdentifier, contact.ProfileName)],
            messages: Enumerable.Range(0, 4).Select(index => MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), contact.WaId, contact.UserIdentifier, Now, "Mensaje " + index))));
        var actor = await OperatorAsync(WhatsAppPermissions.Read);
        using var client = factory.CreateClient();
        var route = $"/api/whatsapp/chats/{contactId}/messages?limit=2";
        using var first = await client.SendAsync(HttpMethod.Get, route, userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var page = await first.ReadJsonAsync();
        var cursor = Uri.EscapeDataString(page.GetProperty("beforeAtUtc").GetString()!);
        var id = page.GetProperty("beforeId").GetGuid();
        using var second = await client.SendAsync(HttpMethod.Get, route + $"&beforeAtUtc={cursor}&beforeId={id}", userId: actor.ToString());
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var older = await second.ReadJsonAsync();
        var recentIds = page.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("id").GetGuid()).ToArray();
        var olderIds = older.GetProperty("messages").EnumerateArray().Select(message => message.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(2, olderIds.Length);
        Assert.Empty(recentIds.Intersect(olderIds));
    }

    // What a statement reads of a table in one execution: what it returns plus what its filters discard, never by a Seq Scan. Run
    // inside the test's own transaction, with the JIT off as in Azure, so it measures the rows the test seeded and then discards.
    private static async Task AssertReadsAtMostAsync(ApplicationDbContext db, CapturedSqlCommand command, string table, long rows)
    {
        var connection = db.Database.GetDbConnection();
        var transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        await using (var jit = connection.CreateCommand())
        {
            jit.Transaction = transaction;
            jit.CommandText = "SET LOCAL jit = off";
            await jit.ExecuteNonQueryAsync(Ct);
        }

        await using var explain = connection.CreateCommand();
        explain.Transaction = transaction;
        explain.CommandText = "EXPLAIN (ANALYZE, FORMAT JSON) " + command.CommandText;
        foreach (var parameter in command.Parameters)
            explain.Parameters.Add(new NpgsqlParameter { ParameterName = parameter.ParameterName, DbType = parameter.DbType, Value = parameter.Value ?? DBNull.Value });
        var json = (string)(await explain.ExecuteScalarAsync(Ct))!;
        using var plan = JsonDocument.Parse(json);
        var scans = Nodes(plan.RootElement[0].GetProperty("Plan"))
            .Where(node => node.TryGetProperty("Relation Name", out var name) && name.GetString() == table).ToArray();
        Assert.NotEmpty(scans);
        foreach (var scan in scans)
        {
            Assert.NotEqual("Seq Scan", scan.GetProperty("Node Type").GetString());
            var read = scan.GetProperty("Actual Rows").GetDouble()
                + (scan.TryGetProperty("Rows Removed by Filter", out var removed) ? removed.GetDouble() : 0);
            Assert.True(read <= rows, $"The page read {read} rows of {table}, more than {rows}:{Environment.NewLine}{json}");
        }

        static IEnumerable<JsonElement> Nodes(JsonElement node) =>
            node.TryGetProperty("Plans", out var children) ? [node, .. children.EnumerateArray().SelectMany(Nodes)] : [node];
    }

    private async Task<(Guid ContactId, byte[] Payload)> ReceiveAsync()
    {
        var phone = MetaWebhook.UniqueWaId();
        var bsuid = MetaWebhook.UniqueBsuid();
        var payload = MetaWebhook.Build(contacts: [MetaWebhook.Contact(phone, bsuid, "Cliente del chat")],
            messages: [MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), phone, bsuid, Now, "Hola, necesito ayuda")]);
        await PostWebhookAsync(payload);
        var contactId = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppContact>().Where(contact => contact.WaId == phone).Select(contact => contact.Id).SingleAsync(Ct));
        return (contactId, payload);
    }

    private async Task PostWebhookAsync(byte[] body)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(body) };
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<Guid> OperatorAsync(params string[] permissions) => factory.InTransactionAsync(async services =>
    {
        var roleName = "chat-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, permissions, Ct);
        var users = services.GetRequiredService<IUserRepository>();
        var user = await users.CreateAsync(Email.Create(roleName + "@example.com").Value, null, false, "Operador", "es", Ct);
        await users.SetRolesAsync(user.Id, [roleName], Ct);
        return user.Id;
    });
}
