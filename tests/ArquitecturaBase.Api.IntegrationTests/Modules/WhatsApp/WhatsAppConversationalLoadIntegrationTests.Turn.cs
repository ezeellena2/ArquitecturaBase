using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-338, E4 with PostgreSQL: the turn of a load through the real dispatch, and the summary it shows confirmed by the real service of
// the load. A neutral owner answers what the proposal makes of the load, as Formularios does.
public sealed partial class WhatsAppConversationalLoadIntegrationTests
{
    private static readonly Guid ReasonField = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b1");

    [Fact]
    public async Task A_text_with_a_load_goes_to_its_turn_and_the_summary_it_shows_saves_with_its_button()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.AddNewerSourceAsync(contact, Ct);

        var work = await PrepareAsync(host, contact);
        Assert.Equal([WhatsAppAssistantAccessPolicy.LoadProposal], work.Operation!.Context.AllowedCapabilities);
        await CompleteTurnAsync(host, contact, work, load, WhatsAppConversationalLoadIntents.Change, "Se rompió la persiana del depósito");

        var changed = await LoadAsync(host, load.Id);
        Assert.Equal((load.Revision + 1, "Se rompió la persiana del depósito", 1), (changed.Revision, changed.Values["motivo"], changed.InterpretedCount));
        var summary = await LatestOutgoingAsync(host, contact);
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, summary.Kind);
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(summary.QuickReplies[0].Id, out _, out var revision, out var action));
        Assert.Equal((changed.Revision, WhatsAppConversationalLoadReplyCodec.Confirm), (revision, action));

        await TapAsync(host, contact, changed, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        Assert.Equal("Se rompió la persiana del depósito", Assert.Single(sink.Captures).Answers["motivo"]);
        Assert.Equal(WhatsAppConversationalLoadState.Confirmed, (await LoadAsync(host, load.Id)).State);
    }

    [Fact]
    public async Task Saying_to_save_it_never_confirms_and_cancelling_with_something_else_leaves_the_message_to_the_general_turn()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.AddNewerSourceAsync(contact, Ct);
        await CompleteTurnAsync(host, contact, await PrepareAsync(host, contact), load, WhatsAppConversationalLoadIntents.Confirm, null);
        Assert.Empty(sink.Captures);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, load.Revision), ((await LoadAsync(host, load.Id)).State, (await LoadAsync(host, load.Id)).Revision));

        await host.AddNewerSourceAsync(contact, Ct);
        var work = await PrepareAsync(host, contact);
        await CompleteTurnAsync(host, contact, work, load, WhatsAppConversationalLoadIntents.CancelAndAsk, null);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, (await LoadAsync(host, load.Id)).State);
        var again = await PrepareAsync(host, contact);
        Assert.NotEqual(work.RequestId, again.RequestId);
        Assert.DoesNotContain(WhatsAppAssistantAccessPolicy.LoadProposal, again.Operation!.Context.AllowedCapabilities);
        Assert.Empty(sink.Captures);
    }

    // AB-367 (review of 2026-12-14): the summary repeats what was read, so without formrecords.read the chat keeps it out, in the queue
    // and once sent; what the person writes stays.
    [Fact]
    public async Task The_summary_of_a_load_is_shown_only_to_who_reads_responses()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.AddNewerSourceAsync(contact, Ct);
        await CompleteTurnAsync(host, contact, await PrepareAsync(host, contact), load, WhatsAppConversationalLoadIntents.Change, "Se rompió la persiana del depósito");
        using var reader = host.Client(host.ReadOnlyOperator);
        using var records = host.Client(host.FirstOperator);
        var route = $"/api/whatsapp/chats/{contact.ContactId}/messages";

        // Without accents: the JSON of the response escapes them.
        const string Read = "persiana del dep";
        var queued = await GetJsonAsync(reader, route);
        Assert.DoesNotContain(Read, queued.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(Read, (await GetJsonAsync(records, route)).GetRawText(), StringComparison.Ordinal);

        await new WhatsAppOutgoingDriver(host.Host.Services).ProcessContactAsync(contact.ContactId, Ct);

        var sent = await GetJsonAsync(reader, route);
        Assert.DoesNotContain(Read, sent.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(sent.GetProperty("messages").EnumerateArray(), message => message.TryGetProperty("loadValues", out var mark) && mark.GetBoolean());
        Assert.Contains(Read, (await GetJsonAsync(records, route)).GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_summary_of_several_messages_leaves_one_reference_of_its_message_to_find()
    {
        var sink = new ConversationalLoadRecordSink();
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        await host.AddNewerSourceAsync(contact, Ct);

        await CompleteTurnAsync(host, contact, await PrepareAsync(host, contact), load, WhatsAppConversationalLoadIntents.Change,
            string.Join(' ', Enumerable.Repeat("palabra", 300)));

        var rows = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>().AsNoTracking()
            .Where(row => row.ContactId == contact.ContactId).ToListAsync(Ct));
        Assert.True(rows.Count > 1);
        var first = Assert.Single(rows, row => row.ActionOrdinal == 0);
        WhatsAppAssistantRequest? found = null;
        await host.ScopeAsync(services => services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            found = await services.GetRequiredService<IWhatsAppAssistantRepository>().GetBySourceAsync(contact.ContactId, first.SourceMessageId,
                WhatsAppAssistantRequestKind.Automatic, token);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct));
        Assert.Equal(first.RequestId, found?.RequestId);
    }

    private Task<WhatsAppAssistantScenario> CreateTurnHostAsync(ConversationalLoadRecordSink sink) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(new NeutralConversationOwner()));
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(new MemoryBrandFiles());
        }));

    private static async Task<WhatsAppAssistantWorkResponse> PrepareAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact)
    {
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, Ct)).Value);
        Assert.NotNull(work);
        return work;
    }

    // The engine read the load and proposed on the revision it read, as the server keeps it now.
    private static async Task CompleteTurnAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, WhatsAppAssistantWorkResponse work,
        WhatsAppConversationalLoad seeded, string intent, string? reason)
    {
        var current = await LoadAsync(host, seeded.Id);
        var operation = work.Operation!;
        var payload = new WhatsAppConversationalLoadProposalPayload(current.Id, current.Revision, intent,
            reason is null ? [] : [new WhatsAppConversationalLoadProposedChange(ReasonField, reason, null)]);
        var outcome = new AssistantOperationResponse(work.RequestId, "completed",
            new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), WhatsAppAssistantAccessPolicy.LoadProposal, payload, AssistantCapabilityRole.None),
            new("http-fixture", 1, "http-fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        await host.CompleteOutcomeAsync(contact.ContactId, outcome, Ct);
    }

    private static Task<WhatsAppOutgoingMessage> LatestOutgoingAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>().AsNoTracking()
            .Where(row => row.ContactId == contact.ContactId)
            .OrderByDescending(row => row.RequestedAtUtc).ThenByDescending(row => row.Id).FirstAsync(Ct));

    // A form of one required question, «Qué pasó» (the key «motivo»): what the load has, with the proposed value applied.
    private sealed class NeutralConversationOwner : IStructuredConversationProposalSource
    {
        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            var answers = new Dictionary<string, string>(request.Answers, StringComparer.Ordinal);
            foreach (var change in request.Changes.Where(change => change.FieldId == ReasonField && change.Value is not null)) answers["motivo"] = change.Value!;
            var question = new StructuredConversationQuestion(ReasonField, "shortText", "Qué pasó", null, true, 600, null, null, null, answers.GetValueOrDefault("motivo"));
            return Task.FromResult<StructuredConversationProposal?>(new(new("Reporte de incidencia", [question]), answers,
                [new(ReasonField, "motivo", "shortText", "Qué pasó", null, true, answers.GetValueOrDefault("motivo"), false, false, null)], []));
        }
    }
}
