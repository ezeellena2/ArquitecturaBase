using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// CC8-A: what the operator sees and does with a load through HTTP. The questions come from a neutral owner; the record source that
// says who reads values is the real one.
public sealed partial class WhatsAppConversationalLoadIntegrationTests
{
    [Fact]
    public async Task The_thread_carries_the_strip_without_values_and_the_load_reads_them_only_with_records_read()
    {
        var forms = new OperatorConversationSource();
        await using var host = await CreateOperatorHostAsync(new ConversationalLoadRecordSink(), forms);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var photo = await PhotoAsync(host, contact, host.Clock.GetUtcNow().UtcDateTime);
        var load = await SeedLoadAsync(host, contact, [new(OperatorConversationSource.Photos, 0, photo, "photo")]);
        using var reader = host.Client(host.ReadOnlyOperator);
        using var records = host.Client(host.FirstOperator);

        var thread = await GetJsonAsync(reader, $"/api/whatsapp/chats/{contact.ContactId}/messages");
        var strip = thread.GetProperty("load");
        Assert.Equal((load.Id, "InProgress", "Reporte", 1, 2), (strip.GetProperty("loadId").GetGuid(), strip.GetProperty("state").GetString(),
            strip.GetProperty("form").GetString(), strip.GetProperty("requiredFilled").GetInt32(), strip.GetProperty("requiredTotal").GetInt32()));
        Assert.DoesNotContain("persiana", thread.GetRawText(), StringComparison.Ordinal);

        var restricted = await GetJsonAsync(reader, $"/api/whatsapp/chats/{contact.ContactId}/load");
        Assert.False(restricted.GetProperty("canReadFormRecords").GetBoolean());
        Assert.Equal(JsonValueKind.Null, restricted.GetProperty("questions").ValueKind);

        var full = await GetJsonAsync(records, $"/api/whatsapp/chats/{contact.ContactId}/load");
        Assert.True(full.GetProperty("canReadFormRecords").GetBoolean());
        var questions = full.GetProperty("questions");
        Assert.Equal("Se rompió la persiana", questions[0].GetProperty("value").GetString());
        var file = Assert.Single(questions[1].GetProperty("files").EnumerateArray());
        // A photo has no name of its own.
        Assert.False(file.TryGetProperty("name", out _));
    }

    [Fact]
    public async Task The_discard_route_needs_send_a_paused_load_and_the_revision_seen()
    {
        await using var host = await CreateOperatorHostAsync(new ConversationalLoadRecordSink(), new OperatorConversationSource());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        using var reader = host.Client(host.ReadOnlyOperator);
        using var sender = host.Client(host.RestrictedOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/load/{load.Id}/discard";

        using (var inCourse = await sender.PostAsJsonAsync(route, new { expectedRevision = load.Revision }, Ct))
            Assert.Equal(HttpStatusCode.Conflict, inCourse.StatusCode);
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);
        using (var denied = await reader.PostAsJsonAsync(route, new { expectedRevision = load.Revision }, Ct))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using (var stale = await sender.PostAsJsonAsync(route, new { expectedRevision = load.Revision - 1 }, Ct))
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using (var discarded = await sender.PostAsJsonAsync(route, new { expectedRevision = load.Revision }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, discarded.StatusCode);

        using var gone = await sender.GetAsync($"/api/whatsapp/chats/{contact.ContactId}/load", Ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        var thread = await GetJsonAsync(sender, $"/api/whatsapp/chats/{contact.ContactId}/messages");
        Assert.False(thread.TryGetProperty("load", out _));
    }

    // Point 2 of the review of 2026-12-14: what was done with each tap is kept when it is resolved, never deduced from the times.
    [Fact]
    public async Task A_tap_in_manual_is_marked_by_what_was_done_even_in_the_same_second_and_says_its_button()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateOperatorHostAsync(sink, new OperatorConversationSource());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);
        var confirm = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        var cancel = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Cancel);
        var old = await RawTapAsync(host, contact, WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision - 1, WhatsAppConversationalLoadReplyCodec.Change));
        await ProcessAsync(host, contact);
        using var reader = host.Client(host.ReadOnlyOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/messages";

        var messages = Messages(await GetJsonAsync(reader, route));

        Assert.Equal("confirm", messages[confirm].GetProperty("loadTap").GetProperty("action").GetString());
        Assert.Equal(load.ReceiptIssuedAtUtc, messages[confirm].GetProperty("loadTap").GetProperty("summaryAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal("cancel", messages[cancel].GetProperty("loadTap").GetProperty("action").GetString());
        // A button of an older summary: the load keeps only the time of the latest one.
        Assert.Equal("change", messages[old].GetProperty("loadTap").GetProperty("action").GetString());
        Assert.False(messages[old].GetProperty("loadTap").TryGetProperty("summaryAtUtc", out _));

        // A tap on a load that had already ended is not on hold.
        Assert.True((await DiscardAsync(host, host.FirstOperator, contact, load, load.Revision)).IsSuccess);
        var late = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        Assert.False(Messages(await GetJsonAsync(reader, route))[late].TryGetProperty("loadTap", out _));
        Assert.Empty(sink.Captures);
    }

    // Point 8: the response goes on the tap that took the receipt, with its values only for who reads responses, on every request.
    [Fact]
    public async Task The_tap_that_confirmed_shows_the_saved_response_and_its_values_only_to_who_reads_them()
    {
        var sink = new ConversationalLoadRecordSink();
        var forms = new OperatorConversationSource();
        var records = new OperatorRecordSource();
        await using var host = await CreateOperatorHostAsync(sink, forms, records);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var confirmed = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        var repeated = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        forms.Saved.Add(load.ReceiptId);
        records.Allowed.Add(host.FirstOperator);
        records.Receipt = load.ReceiptId;
        using var reader = host.Client(host.ReadOnlyOperator);
        using var actor = host.Client(host.FirstOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/messages";

        var withoutValues = Messages(await GetJsonAsync(reader, route));
        var reply = withoutValues[confirmed].GetProperty("formReply");
        Assert.True(reply.GetProperty("conversational").GetBoolean());
        Assert.Equal(("Completed", "REP-000041", "PendingApproval"), (reply.GetProperty("state").GetString(), reply.GetProperty("number").GetString(),
            reply.GetProperty("approval").GetString()));
        Assert.Equal(JsonValueKind.Null, reply.GetProperty("values").ValueKind);
        Assert.False(withoutValues[repeated].TryGetProperty("formReply", out var none) && none.ValueKind != JsonValueKind.Null);

        var withValues = Messages(await GetJsonAsync(actor, route))[confirmed].GetProperty("formReply");
        Assert.Equal("Se rompió la persiana", withValues.GetProperty("values")[0].GetProperty("value").GetString());

        records.Allowed.Clear();
        var revoked = Messages(await GetJsonAsync(actor, route))[confirmed].GetProperty("formReply");
        Assert.Equal(JsonValueKind.Null, revoked.GetProperty("values").ValueKind);
    }

    [Fact]
    public async Task The_load_routes_need_a_session_read_and_the_load_of_that_conversation_in_time()
    {
        var records = new OperatorRecordSource();
        await using var host = await CreateOperatorHostAsync(new ConversationalLoadRecordSink(), new OperatorConversationSource(), records);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var other = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        records.Allowed.Add(host.FirstOperator);
        using var anonymous = host.Client();
        using var outsider = host.Client(contact.RecipientId);
        using var sender = host.Client(host.FirstOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/load";

        using (var unauthenticated = await anonymous.GetAsync(route, Ct)) Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        using (var forbidden = await outsider.GetAsync(route, Ct)) Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.True((await GetJsonAsync(sender, route)).GetProperty("canReadFormRecords").GetBoolean());
        // Revoked between two reads: the next one comes without values.
        records.Allowed.Clear();
        Assert.Equal(JsonValueKind.Null, (await GetJsonAsync(sender, route)).GetProperty("questions").ValueKind);

        // The load of another conversation is not there.
        using (var foreign = await sender.PostAsJsonAsync($"/api/whatsapp/chats/{other.ContactId}/load/{load.Id}/discard",
            new { expectedRevision = load.Revision }, Ct))
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);

        // Point 7: once its time ran out it is no load, for reading and for discarding, before the retention marks it.
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);
        host.Clock.Advance(TimeSpan.FromHours(25));
        using var gone = await sender.GetAsync(route, Ct);
        using var discard = await sender.PostAsJsonAsync($"{route}/{load.Id}/discard", new { expectedRevision = load.Revision }, Ct);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (gone.StatusCode, discard.StatusCode));
    }

    // Points 3, 6 and 9: while it confirms or once it gave up there is no «vence», the uncertain one says so, and a file whose message
    // is gone takes the time the load started.
    [Fact]
    public async Task A_load_that_does_not_expire_says_no_time_and_a_lost_file_takes_the_start_of_the_load()
    {
        await using var host = await CreateOperatorHostAsync(new ConversationalLoadRecordSink(), new OperatorConversationSource());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact, [new(OperatorConversationSource.Photos, 0, Guid.CreateVersion7(), "photo")]);
        using var actor = host.Client(host.FirstOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/messages";

        var detail = await GetJsonAsync(actor, $"/api/whatsapp/chats/{contact.ContactId}/load");
        var file = Assert.Single(detail.GetProperty("questions")[1].GetProperty("files").EnumerateArray());
        Assert.Equal(load.CreatedAtUtc, file.GetProperty("receivedAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));

        await host.InTransactionAsync(async services =>
        {
            var current = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().SingleAsync(item => item.Id == load.Id, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var files = current.Files.Select(item => new WhatsAppConversationalLoadSealedFile(item.FieldId, item.Position, item.MessageId, item.Type, "key", "foto.jpg",
                "image/jpeg", new string('a', 64))).ToArray();
            Assert.True(current.BeginConfirm(current.Revision, Guid.CreateVersion7(), MetaWebhook.UniqueWaMessageId(), files, now, now).IsSuccess);
            return true;
        }, Ct);
        var confirming = (await GetJsonAsync(actor, route)).GetProperty("load");
        Assert.Equal((JsonValueKind.Null, false), (confirming.GetProperty("expiresAtUtc").ValueKind, confirming.GetProperty("uncertain").GetBoolean()));

        await host.InTransactionAsync(async services =>
        {
            var current = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppConversationalLoad>().SingleAsync(item => item.Id == load.Id, Ct);
            Assert.True(current.GiveUpConfirming(current.ReceiptId, host.Clock.GetUtcNow().UtcDateTime).IsSuccess);
            return true;
        }, Ct);
        var uncertain = (await GetJsonAsync(actor, route)).GetProperty("load");
        Assert.Equal((JsonValueKind.Null, true), (uncertain.GetProperty("expiresAtUtc").ValueKind, uncertain.GetProperty("uncertain").GetBoolean()));
    }

    // Point 4: the thread of a conversation with a load stays within its budget, and a page of history reads no load.
    [Fact]
    public async Task A_warm_thread_with_a_load_stays_within_its_commands_and_history_carries_no_strip()
    {
        await using var host = await CreateOperatorHostAsync(new ConversationalLoadRecordSink(), new OperatorConversationSource());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Change);
        await ProcessAsync(host, contact);
        using var actor = host.Client(host.FirstOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/messages";
        var warm = await GetJsonAsync(actor, route);
        Assert.True(warm.TryGetProperty("load", out _));

        using (var sql = factory.CaptureSqlCommands())
        {
            await GetJsonAsync(actor, route);
            sql.AssertMaxCommands(9);
        }

        var first = warm.GetProperty("messages")[0];
        var history = await GetJsonAsync(actor, route + $"?beforeAtUtc={Uri.EscapeDataString(host.Clock.GetUtcNow().UtcDateTime.AddHours(1).ToString("O"))}"
            + $"&beforeId={first.GetProperty("id").GetGuid()}");
        Assert.False(history.TryGetProperty("load", out _));
    }

    private static Dictionary<Guid, JsonElement> Messages(JsonElement thread) =>
        thread.GetProperty("messages").EnumerateArray().ToDictionary(message => message.GetProperty("id").GetGuid());

    private Task<WhatsAppAssistantScenario> CreateOperatorHostAsync(ConversationalLoadRecordSink sink, OperatorConversationSource forms,
        OperatorRecordSource? records = null) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            if (records is not null) services.Replace(ServiceDescriptor.Scoped<IStructuredRecordSource>(_ => records));
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationSource>(forms));
            services.RemoveAll<ArquitecturaBase.Application.Interfaces.Integrations.Files.IPrivateFileStore>();
            services.AddSingleton<ArquitecturaBase.Application.Interfaces.Integrations.Files.IPrivateFileStore>(new MemoryBrandFiles());
        }));

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string route)
    {
        using var response = await client.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    // Who reads responses, changed between two requests, and the values of the one the load saved.
    private sealed class OperatorRecordSource : IStructuredRecordSource
    {
        public HashSet<Guid> Allowed { get; } = [];
        public Guid Receipt { get; set; }

        public Task<StructuredRecordReadResult> ReadAsync(Guid actorUserId, string culture, IReadOnlyCollection<Guid> sourceReceiptIds,
            CancellationToken cancellationToken)
        {
            var allowed = Allowed.Contains(actorUserId);
            var replies = new Dictionary<Guid, StructuredRecordReadReply>();
            if (allowed && sourceReceiptIds.Contains(Receipt))
                replies[Receipt] = new(Receipt, Guid.CreateVersion7(), "REP-000041", DefinitionId, VersionId, 2, "Reporte",
                    [new(OperatorConversationSource.Reason, "motivo", "longText", "Qué pasó", "Se rompió la persiana")]);
            return Task.FromResult(new StructuredRecordReadResult(allowed, replies));
        }
    }

    private sealed class OperatorConversationSource : IStructuredConversationSource
    {
        public static readonly Guid Reason = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b1");
        public static readonly Guid Photos = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b2");
        public List<Guid> Saved { get; } = [];

        public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<StructuredConversationView?>(new("Reporte", 1, 2,
            [
                new(Reason, "motivo", "longText", "Qué pasó", request.Answers.GetValueOrDefault("motivo"), null, false),
                new(Photos, "fotos", "photo", "Fotos", null, null, false),
            ]));

        public Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredConversationSaved>>(
            [.. sourceReceiptIds.Where(Saved.Contains).Select(receipt => new StructuredConversationSaved(receipt, Guid.CreateVersion7(), "REP-000041",
                DefinitionId, VersionId, 2, "Reporte", "PendingApproval"))]);

        public Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}
