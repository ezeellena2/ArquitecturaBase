using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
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

    [Fact]
    public async Task A_tap_in_manual_is_marked_and_the_tap_that_confirmed_shows_the_saved_response()
    {
        var sink = new ConversationalLoadRecordSink();
        var forms = new OperatorConversationSource();
        await using var host = await CreateOperatorHostAsync(sink, forms);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Manual);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var paused = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await SetModeAsync(host, contact, load, WhatsAppConversationMode.Assistant);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var confirmed = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);
        forms.Saved.Add(load.ReceiptId);
        using var reader = host.Client(host.ReadOnlyOperator);

        var thread = await GetJsonAsync(reader, $"/api/whatsapp/chats/{contact.ContactId}/messages");

        Assert.False(thread.TryGetProperty("load", out _));
        var messages = thread.GetProperty("messages").EnumerateArray().ToDictionary(message => message.GetProperty("id").GetGuid());
        var tap = messages[paused].GetProperty("loadTap");
        Assert.Equal(load.ReceiptIssuedAtUtc, tap.GetProperty("summaryAtUtc").GetDateTime(), TimeSpan.FromMilliseconds(1));
        Assert.False(messages[paused].TryGetProperty("formReply", out var none) && none.ValueKind != JsonValueKind.Null);
        var reply = messages[confirmed].GetProperty("formReply");
        Assert.False(messages[confirmed].TryGetProperty("loadTap", out _));
        Assert.True(reply.GetProperty("conversational").GetBoolean());
        Assert.Equal(("Completed", "REP-000041", "PendingApproval"), (reply.GetProperty("state").GetString(), reply.GetProperty("number").GetString(),
            reply.GetProperty("approval").GetString()));
        // Without formrecords.read the number is shown, not the values.
        Assert.Equal(JsonValueKind.Null, reply.GetProperty("values").ValueKind);
    }

    private Task<WhatsAppAssistantScenario> CreateOperatorHostAsync(ConversationalLoadRecordSink sink, OperatorConversationSource forms) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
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

    private sealed class OperatorConversationSource : IStructuredConversationSource
    {
        public static readonly Guid Reason = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b1");
        public static readonly Guid Photos = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b2");
        public List<Guid> Saved { get; } = [];

        public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<StructuredConversationView?>(new("Reporte", 1, 2,
            [
                new(Reason, "motivo", "longText", "Qué pasó", request.Answers.GetValueOrDefault("motivo")),
                new(Photos, "fotos", "photo", "Fotos", null),
            ]));

        public Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredConversationSaved>>(
            [.. sourceReceiptIds.Where(Saved.Contains).Select(receipt => new StructuredConversationSaved(receipt, Guid.CreateVersion7(), "REP-000041",
                DefinitionId, VersionId, 2, "Reporte", "PendingApproval"))]);
    }
}
