using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-338, E4 part 4 with PostgreSQL: the tap on an option decoded by the server in the real round of the contact, the texts of a saved
// load, the summary of the version a load moved to (CC-D10) and the offer a load spends when it starts. A neutral owner answers for
// Formularios: a form with «Qué pasó» and the options of «Prioridad».
public sealed partial class WhatsAppConversationalLoadIntegrationTests
{
    private static readonly Guid PriorityField = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b2");
    private static readonly Guid High = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b3");
    private static readonly Guid Low = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b4");

    [Fact]
    public async Task A_tap_on_an_option_is_taken_by_the_real_round_without_the_model()
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var tap = await AnswerTapAsync(host, contact, load.Id, load.Revision, 0, "Alta");

        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        var changed = await LoadAsync(host, load.Id);
        Assert.Equal((load.Revision + 1, High.ToString("D")), (changed.Revision, changed.Values["prioridad"]));
        Assert.Empty(host.Operations.SubmitRequests);
        Assert.Equal(0, changed.InterpretedCount);
        var summary = await LatestOutgoingAsync(host, contact);
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(summary.QuickReplies[0].Id, out _, out var revision, out _));
        Assert.Equal(changed.Revision, revision);
        Assert.NotNull(await ReferenceAsync(host, contact, tap));
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("title")]
    public async Task An_old_tap_on_an_option_is_answered_as_an_old_button_by_the_real_round(string change)
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var tap = await AnswerTapAsync(host, contact, load.Id, change == "revision" ? load.Revision - 1 : load.Revision, 0, change == "title" ? "Baja" : "Alta");

        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        Assert.Equal(Replaced, await ReplyAsync(host, contact, tap));
        Assert.Equal(load.Revision, (await LoadAsync(host, load.Id)).Revision);
        Assert.Empty(host.Operations.SubmitRequests);
    }

    // B3: the owner says the number with its form's prefix, where the app shows it and whether it waits for approval.
    [Fact]
    public async Task A_saved_load_says_its_number_where_the_app_shows_it_and_that_it_waits_for_approval()
    {
        var sink = new ConversationalLoadRecordSink();
        sink.Next.Enqueue(new("Completed", Guid.NewGuid(), 42, null)
            { Presentation = new("INC-000042", "/formularios/x/respuestas/y", true) });
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var tap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var reply = await ReplyAsync(host, contact, tap);
        Assert.StartsWith("Listo: guardé *INC-000042*.", reply);
        Assert.EndsWith(" Queda por aprobar.", reply);
        Assert.DoesNotContain("tu respuesta con el número", reply, StringComparison.Ordinal);
    }

    // CC-D10: the version is no longer conversed and another is; the load moves to it and shows its summary again, not a loose text.
    [Fact]
    public async Task A_load_moved_to_the_version_conversed_now_shows_its_summary_again()
    {
        var sink = new ConversationalLoadRecordSink { Move = new(Guid.NewGuid(), new Dictionary<string, string> { ["motivo"] = "Se rompió la persiana" },
            new Dictionary<Guid, string>()) };
        sink.Next.Enqueue(new("Rejected", null, null, WhatsAppConversationalLoadService.ConversationUnavailableCode));
        await using var host = await CreateTurnHostAsync(sink);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        var tap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var moved = await LoadAsync(host, load.Id);
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, sink.Move.VersionId), (moved.State, moved.VersionId));
        Assert.StartsWith("El formulario se actualizó, así que todavía no guardé la respuesta.\n\n*Reporte de incidencia* · revisá antes de confirmar",
            await ReplyAsync(host, contact, tap));
        var summary = await LatestOutgoingAsync(host, contact);
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(summary.QuickReplies[0].Id, out var loadId, out var revision, out var action));
        Assert.Equal((moved.Id, moved.Revision, WhatsAppConversationalLoadReplyCodec.Confirm), (loadId, revision, action));
        Assert.Single(sink.Captures);
    }

    // B1 (CC-D7): the first message of a load that starts names its form, so it counts as the offer of the day, once; the messages of the
    // turn of a load do not.
    [Fact]
    public async Task A_load_that_starts_counts_as_an_offer_of_the_day_and_its_turns_do_not()
    {
        await using var host = await CreateTurnHostAsync(new ConversationalLoadRecordSink());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        await OfferedAsync(host, contact, DefinitionId);
        await OfferedAsync(host, contact, null);

        var offers = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>()
            .CountOffersAsync(contact.ContactId, now.AddHours(-1), now.AddHours(1), Ct));

        Assert.Equal(1, offers);
    }

    private Task<WhatsAppAssistantScenario> CreateChoiceHostAsync(ConversationalLoadRecordSink sink) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(new ChoiceOwner()));
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(new MemoryBrandFiles());
        }));

    // The person tapped an option of the missing question of that revision, as WhatsApp sends it: the title and the id.
    private static Task<Guid> AnswerTapAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, Guid loadId, long revision, int place,
        string title) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var message = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, title,
            $"{WhatsAppConversationalLoadReplyCodec.AnswerPrefix}{loadId:N}:{revision}:{place}", now);
        message.Classify(WhatsAppMessagePurpose.Business);
        message.SetInboundSequence(row.RegisterInboundMessage());
        message.MarkProcessed(now);
        row.RecordInbound(row.WaId, row.UserIdentifier, row.ProfileName, now);
        db.Add(message);
        return message.Id;
    }, Ct);

    // A reference that answered with a message of its own: one that names a form (a load that started) or none (a turn of a load).
    private static Task<bool> OfferedAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, Guid? definitionId) =>
        host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var source = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, "Se rompió la persiana", null, now);
            source.Classify(WhatsAppMessagePurpose.Business);
            source.SetInboundSequence(row.RegisterInboundMessage());
            source.MarkProcessed(now);
            db.Add(source);
            var reference = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), row.Id, source.Id, contact.RecipientId, contact.RecipientId,
                WhatsAppAssistantRequestKind.Automatic, row.ModeRevision, row.LinkRevision, "{}", now, now.AddDays(1));
            var outgoing = WhatsAppOutgoingMessage.CreateAssistantQuickReplies(contact.RecipientId, row.Id, reference.RequestId, "Elegí *Prioridad*.",
                [new($"{WhatsAppConversationalLoadReplyCodec.AnswerPrefix}{Guid.NewGuid():N}:1:0", "Alta", 0)], now, row.LinkRevision, row.WaId!, row.ModeRevision);
            Assert.True(reference.Ready(Guid.NewGuid(), definitionId, now));
            Assert.True(reference.Accept(outgoing.Id, new string('f', 64), null, now));
            db.Add(reference);
            db.Add(outgoing);
            return true;
        }, Ct);

    // «Qué pasó» and «Prioridad», both required, with what the load has and the proposed value applied.
    private sealed class ChoiceOwner : IStructuredConversationProposalSource
    {
        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            var answers = new Dictionary<string, string>(request.Answers, StringComparer.Ordinal);
            foreach (var change in request.Changes.Where(change => change.FieldId == PriorityField && change.Value is not null)) answers["prioridad"] = change.Value!;
            StructuredConversationOption[] options = [new(High, "Alta"), new(Low, "Baja")];
            var priority = answers.GetValueOrDefault("prioridad") is { } chosen ? options.SingleOrDefault(option => option.Id.ToString("D") == chosen)?.Title : null;
            var reason = new StructuredConversationQuestion(ReasonField, "shortText", "Qué pasó", null, true, 600, null, null, null, answers.GetValueOrDefault("motivo"));
            return Task.FromResult<StructuredConversationProposal?>(new(new("Reporte de incidencia", [reason]), answers,
                [
                    new(ReasonField, "motivo", "shortText", "Qué pasó", null, true, answers.GetValueOrDefault("motivo"), false, false, null),
                    new(PriorityField, "prioridad", "choice", "Prioridad", null, true, priority, false, false, options),
                ], []));
        }
    }
}
