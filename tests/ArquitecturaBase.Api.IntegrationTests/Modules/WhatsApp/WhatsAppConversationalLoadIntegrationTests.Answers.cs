using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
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
    [InlineData("field")]
    [InlineData("title")]
    public async Task An_old_tap_on_an_option_is_answered_according_to_whether_the_revision_or_the_title_changed(string change)
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        var tap = await AnswerTapAsync(host, contact, load.Id, change == "revision" ? load.Revision - 1 : load.Revision, 0,
            change == "title" ? "Baja" : "Alta", change == "field" ? Guid.NewGuid() : PriorityField);

        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        var reply = await ReplyAsync(host, contact, tap);
        if (change == "title")
            Assert.Equal("Falta *Prioridad*.\n\nElegí *Prioridad*.", reply);
        else
            Assert.Equal(Replaced, reply);
        Assert.Equal(load.Revision, (await LoadAsync(host, load.Id)).Revision);
        Assert.Empty(host.Operations.SubmitRequests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancelled_or_expired_load_names_its_form_on_a_later_tap(bool expired)
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink(), new NamedViewSource());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        if (expired)
        {
            host.Clock.Advance(TimeSpan.FromHours(25));
        }
        else
        {
            var cancelTap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Cancel);
            await ProcessAsync(host, contact);
            Assert.Equal("Cancelé la carga de *Reporte de incidencia*. No se guardó nada.", await ReplyAsync(host, contact, cancelTap));
        }

        var tap = await TapAsync(host, contact, load, WhatsAppConversationalLoadReplyCodec.Confirm);
        await ProcessAsync(host, contact);

        var reply = await ReplyAsync(host, contact, tap);
        if (expired)
            Assert.StartsWith("La carga de *Reporte de incidencia* venció porque pasaron 24 horas sin cambios.", reply);
        else
            Assert.Equal("Cancelé la carga de *Reporte de incidencia*. No se guardó nada.", reply);
    }

    [Fact]
    public async Task Two_questions_of_the_same_catalog_distinguish_their_option_taps_by_field_hash()
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink(), proposalSource: new TwoCatalogChoiceOwner());
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);

        // First tap answers PriorityField («Alta»); second tap reuses PriorityField's button id while BackupPriorityField is now missing → Replaced!
        var firstTap = await AnswerTapAsync(host, contact, load.Id, load.Revision, 0, "Alta", PriorityField);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        var afterFirst = await LoadAsync(host, load.Id);
        Assert.Equal(High.ToString("D"), afterFirst.Values["prioridad"]);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var wrongFieldTap = await AnswerTapAsync(host, contact, afterFirst.Id, afterFirst.Revision, 0, "Alta", PriorityField);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        Assert.Equal(Replaced, await ReplyAsync(host, contact, wrongFieldTap));
        Assert.False((await LoadAsync(host, load.Id)).Values.ContainsKey("respaldo"));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var secondTap = await AnswerTapAsync(host, contact, afterFirst.Id, afterFirst.Revision, 1, "Baja", TwoCatalogChoiceOwner.BackupPriorityField);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        Assert.Equal(Low.ToString("D"), (await LoadAsync(host, load.Id)).Values["respaldo"]);
    }

    [Fact]
    public async Task With_an_agent_an_option_tap_waits_behind_an_earlier_unanswered_text_without_masking_it()
    {
        await using var host = await CreateChoiceHostAsync(new ConversationalLoadRecordSink());
        host.Operations.AllowSubmit = true;
        var contact = await host.ContactAsync(Ct, automatic: true);
        var load = await SeedLoadAsync(host, contact);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var agent = WhatsAppAssistantAgent.Create("es");
            Assert.True(agent.Update(new("Asistente", "Soy el asistente.", "Claro.", "Ayuda.", "Nada.", new("Te paso con una persona.", null)),
                [], WhatsAppAssistantAgentLimits.DefaultLimits).IsSuccess);
            db.Set<WhatsAppAssistantAgent>().Add(agent);
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            db.Add(WhatsAppOutgoingMessage.CreateAssistantText(contact.RecipientId, row.Id, Guid.CreateVersion7(), "Elegí *Prioridad*.",
                now, row.LinkRevision, row.WaId!, row.ModeRevision));
            return true;
        }, Ct);

        // Text «Se rompió el portón» arrives after the queued prompt (burst waits 4s); 1s later the person taps «Alta» (FORM_LOAD_ANSWER:).
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await InboundTextAsync(host, contact, "Se rompió el portón");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var tap = await AnswerTapAsync(host, contact, load.Id, load.Revision, 0, "Alta", PriorityField);

        // Advance past burst quiet (5s): the processor MUST submit «Se rompió el portón» first, without «Alta» mixed in!
        host.Clock.Advance(TimeSpan.FromSeconds(5));
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        var submitted = Assert.Single(host.Operations.SubmitRequests);
        Assert.Equal("Se rompió el portón", submitted.Text);

        // Complete the text turn: it updates «motivo» to revision+1 and wakes the contact for the queued tap «Alta» (which is now stale revision → Replaced).
        var current = await LoadAsync(host, load.Id);
        var outcome = new ArquitecturaBase.Application.Models.Assistant.AssistantOperationResponse(submitted.RequestId, "completed",
            new(Guid.NewGuid(), Guid.NewGuid(), WhatsAppAssistantAccessPolicy.LoadProposal,
                new WhatsAppConversationalLoadProposalPayload(current.Id, current.Revision, WhatsAppConversationalLoadIntents.Change,
                    [new(ReasonField, "Se rompió el portón", null)]), AssistantCapabilityRole.None),
            new("http-fixture", 1, "http-fixture", 1, submitted.OccurredAtUtc, submitted.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        var updated = await LoadAsync(host, load.Id);
        Assert.Equal("Se rompió el portón", updated.Values["motivo"]);
        Assert.Equal(Replaced, await ReplyAsync(host, contact, tap));
    }

    [Fact]
    public async Task Without_a_registered_conversation_channel_the_host_does_not_start_a_conversational_load()
    {
        var formSource = new B1FormSource();
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            // WhatsApp registers its channel since E6: without it, as in an installation without the module.
            services.RemoveAll<IStructuredConversationChannel>();
            services.Replace(ServiceDescriptor.Singleton<IStructuredFormSource>(formSource));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(new ChoiceOwner()));
        }));
        host.Operations.AllowSubmit = true;
        var contact = await host.ContactAsync(Ct, automatic: true);
        await InboundTextAsync(host, contact, "Quiero reportar una incidencia");
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        var submitted = Assert.Single(host.Operations.SubmitRequests);

        var outcome = new ArquitecturaBase.Application.Models.Assistant.AssistantOperationResponse(submitted.RequestId, "completed",
            new(Guid.NewGuid(), Guid.NewGuid(), new("forms.propose-registration", 1),
                new ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantNoReplyPayload("not_form"), AssistantCapabilityRole.Registration),
            new("http-fixture", 1, "http-fixture", 1, submitted.OccurredAtUtc, submitted.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        Assert.True(formSource.LastPrefillForSending);
        var activeLoads = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppConversationalLoad>().CountAsync(row => row.ContactId == contact.ContactId, Ct));
        Assert.Equal(0, activeLoads);
    }

    [Fact]
    public async Task With_a_registered_conversation_channel_clarification_then_choice_starts_the_load_and_spends_one_offer()
    {
        var formSource = new B1FormSource();
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IStructuredConversationChannel, TestConversationChannel>();
            services.Replace(ServiceDescriptor.Singleton<IStructuredFormSource>(formSource));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(new ChoiceOwner()));
        }));
        host.Operations.AllowSubmit = true;
        var contact = await host.ContactAsync(Ct, automatic: true);
        var startUtc = host.Clock.GetUtcNow().UtcDateTime;

        await InboundTextAsync(host, contact, "Tengo un problema");
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        var submitted = Assert.Single(host.Operations.SubmitRequests);

        var clarifyProposalId = Guid.NewGuid();
        var outcome = new ArquitecturaBase.Application.Models.Assistant.AssistantOperationResponse(submitted.RequestId, "completed",
            new(Guid.NewGuid(), clarifyProposalId, new("forms.clarify-registration", 1),
                new ArquitecturaBase.Application.Modules.WhatsApp.Models.WhatsAppAssistantNoReplyPayload("not_form"), AssistantCapabilityRole.Clarification),
            new("http-fixture", 1, "http-fixture", 1, submitted.OccurredAtUtc, submitted.Context.ChannelId), null);
        host.Operations.Complete(outcome);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);

        var question = await LatestOutgoingAsync(host, contact);
        await new WhatsAppOutgoingDriver(host.Host.Services).ProcessContactAsync(contact.ContactId, Ct);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, (await LatestOutgoingAsync(host, contact)).State);
        var button = question.QuickReplies[0];
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await RawTapAsync(host, contact, button.Id);
        await host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>().ProcessPendingAsync(Ct);
        await new WhatsAppOutgoingDriver(host.Host.Services).ProcessContactAsync(contact.ContactId, Ct);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, (await LatestOutgoingAsync(host, contact)).State);

        var activeLoad = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppConversationalLoad>().AsNoTracking().SingleAsync(row => row.ContactId == contact.ContactId, Ct));
        Assert.Equal((WhatsAppConversationalLoadState.InProgress, DefinitionId, VersionId),
            (activeLoad.State, activeLoad.DefinitionId, activeLoad.VersionId));
        var offers = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantReader>()
            .CountOffersAsync(contact.ContactId, startUtc.AddMinutes(-5), host.Clock.GetUtcNow().UtcDateTime.AddMinutes(5), Ct));
        Assert.Equal(1, offers);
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

    private Task<WhatsAppAssistantScenario> CreateChoiceHostAsync(ConversationalLoadRecordSink sink,
        IStructuredConversationSource? viewSource = null, IStructuredConversationProposalSource? proposalSource = null) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IStructuredRecordSink>(sink));
            services.Replace(ServiceDescriptor.Singleton<IStructuredConversationProposalSource>(proposalSource ?? new ChoiceOwner()));
            if (viewSource is not null)
                services.Replace(ServiceDescriptor.Singleton<IStructuredConversationSource>(viewSource));
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(new MemoryBrandFiles());
        }));

    private static Task<Guid> InboundTextAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, string text) =>
        host.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
            var now = host.Clock.GetUtcNow().UtcDateTime;
            var message = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.Text, text, null, now);
            message.Classify(WhatsAppMessagePurpose.Business);
            message.SetInboundSequence(row.RegisterInboundMessage());
            message.MarkProcessed(now);
            row.RecordInbound(row.WaId, row.UserIdentifier, row.ProfileName, now);
            db.Add(message);
            return message.Id;
        }, Ct);

    // The person tapped an option of the missing question of that revision, as WhatsApp sends it: the title and the id.
    private static Task<Guid> AnswerTapAsync(WhatsAppAssistantScenario host, WhatsAppAssistantContact contact, Guid loadId, long revision, int place,
        string title, Guid? fieldId = null) => host.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var row = await db.Set<WhatsAppContact>().SingleAsync(item => item.Id == contact.ContactId, Ct);
        var now = host.Clock.GetUtcNow().UtcDateTime;
        var encoded = revision >= 1
            ? WhatsAppConversationalLoadReplyCodec.EncodeAnswer(loadId, revision, fieldId ?? PriorityField, place)
            : $"{WhatsAppConversationalLoadReplyCodec.AnswerPrefix}{loadId:N}:0:{WhatsAppConversationalLoadReplyCodec.FieldHash(fieldId ?? PriorityField)}:{place}";
        var message = WhatsAppMessage.Inbound(row.Id, MetaWebhook.UniqueWaMessageId(), WhatsAppMessageKind.ButtonReply, title, encoded, now);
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
                [new(WhatsAppConversationalLoadReplyCodec.EncodeAnswer(Guid.NewGuid(), 1, PriorityField, 0), "Alta", 0)], now, row.LinkRevision, row.WaId!, row.ModeRevision);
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
            foreach (var change in request.Changes.Where(change => change.FieldId == ReasonField && change.Value is not null)) answers["motivo"] = change.Value!;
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

    private sealed class TwoCatalogChoiceOwner : IStructuredConversationProposalSource
    {
        public static readonly Guid BackupPriorityField = Guid.Parse("0193a5c2-0000-7000-8000-0000000003b9");

        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            var answers = new Dictionary<string, string>(request.Answers, StringComparer.Ordinal);
            foreach (var change in request.Changes)
            {
                if (change.FieldId == PriorityField && change.Value is not null) answers["prioridad"] = change.Value;
                if (change.FieldId == BackupPriorityField && change.Value is not null) answers["respaldo"] = change.Value;
            }
            StructuredConversationOption[] options = [new(High, "Alta"), new(Low, "Baja")];
            string? TitleOf(string key) => answers.GetValueOrDefault(key) is { } chosen
                ? options.SingleOrDefault(option => option.Id.ToString("D") == chosen)?.Title : null;
            return Task.FromResult<StructuredConversationProposal?>(new(new("Reporte de incidencia", []), answers,
                [
                    new(ReasonField, "motivo", "shortText", "Qué pasó", null, true, answers.GetValueOrDefault("motivo"), false, false, null),
                    new(PriorityField, "prioridad", "choice", "Prioridad", null, true, TitleOf("prioridad"), false, false, options),
                    new(BackupPriorityField, "respaldo", "choice", "Prioridad secundaria", null, true, TitleOf("respaldo"), false, false, options),
                ], []));
        }
    }

    private sealed class TestConversationChannel : IStructuredConversationChannel
    {
        public string ChannelId => "phone";
    }

    private sealed class NamedViewSource : IStructuredConversationSource
    {
        public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<StructuredConversationView?>(new("Reporte de incidencia", 0, 2, []));

        public Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredConversationSaved>>([]);

        public Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class B1FormSource : IStructuredFormSource
    {
        private static readonly Guid OtherDefinition = Guid.NewGuid();
        private static readonly Guid OtherVersion = Guid.NewGuid();
        public bool LastPrefillForSending { get; private set; }

        private static StructuredFormSelectionRow ConversedForm => new(DefinitionId, VersionId, 1, "INC",
            new Dictionary<string, string> { ["es"] = "Reporte de incidencia", ["en"] = "Incident report" }, 2,
            new Dictionary<string, string> { ["es"] = "Enviar", ["en"] = "Send" })
        {
            DefinitionRevision = 1,
            Converses = true,
            SendsChannelForm = false,
        };

        public Task<ArquitecturaBase.Domain.Results.Result<StructuredFormPrefillResponse>> ValidatePrefillAsync(
            StructuredFormPrefillRequest request, CancellationToken cancellationToken)
        {
            LastPrefillForSending = request.ForSending || request.RequiresChannelForm;
            if (request.ForSending || request.RequiresChannelForm)
                return Task.FromResult(ArquitecturaBase.Domain.Results.Result.Failure<StructuredFormPrefillResponse>(
                    ArquitecturaBase.Domain.Modules.WhatsApp.FlowErrors.StateConflict));
            return Task.FromResult(ArquitecturaBase.Domain.Results.Result.Success(
                new StructuredFormPrefillResponse(ConversedForm, 1, [], [], "Incidencia", "es")));
        }

        public Task<ArquitecturaBase.Domain.Results.Result<StructuredFormClarificationResponse>> ValidateClarificationAsync(
            StructuredFormClarificationRequest request, CancellationToken cancellationToken)
        {
            if (request.ForSending || request.RequiresChannelForm)
                return Task.FromResult(ArquitecturaBase.Domain.Results.Result.Failure<StructuredFormClarificationResponse>(
                    ArquitecturaBase.Domain.Modules.WhatsApp.FlowErrors.StateConflict));
            var selected = request.SelectedDefinitionId == DefinitionId
                ? new StructuredFormPrefillResponse(ConversedForm, 1, [], [], "Elegido", "es")
                : null;
            return Task.FromResult(ArquitecturaBase.Domain.Results.Result.Success(new StructuredFormClarificationResponse(
                "¿Cuál formulario?", [new(DefinitionId, VersionId, "Reporte de incidencia", 1), new(OtherDefinition, OtherVersion, "Otro", 1)])
            {
                SelectedForm = selected,
            }));
        }

        public Task<bool> HasEligibleAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken) => Task.FromResult(true);
        public Task<ArquitecturaBase.Application.Common.Pagination.PagedResult<StructuredFormSelectionRow>> ListAsync(Guid recipientUserId, string recipientCulture, ListStructuredFormsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<StructuredFormSelectionRow?> FindAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken) => Task.FromResult<StructuredFormSelectionRow?>(null);
        public Task<StructuredFormSelectionRow?> FindAcceptedSessionAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
            Task.FromResult<StructuredFormSelectionRow?>(definitionId == DefinitionId && versionId == VersionId ? ConversedForm
                : definitionId == OtherDefinition && versionId == OtherVersion
                ? new StructuredFormSelectionRow(OtherDefinition, OtherVersion, 1, "OTR",
                    new Dictionary<string, string> { ["es"] = "Otro", ["en"] = "Other" }, 1,
                    new Dictionary<string, string> { ["es"] = "Enviar", ["en"] = "Send" }) { DefinitionRevision = 1 }
                : null);
        public Task<StructuredFormPreparationResponse> PrepareAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, bool forSending, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSelectionAsync(Guid definitionId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<StructuredAssistantFormRow>> ListOfferableFormsAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredAssistantFormRow>>([]);
        public Task<IReadOnlyList<StructuredAssistantFormRow>> ListAssistantFormsAsync(string culture, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredAssistantFormRow>>([]);
        public Task<ArquitecturaBase.Domain.Results.Result<StructuredFormSuggestionsResponse>> ListSuggestionsAsync(Guid recipientUserId, string recipientCulture, Guid sourceRecordId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ArquitecturaBase.Domain.Results.Result<StructuredFormSuggestionPreparationResponse>> PrepareSuggestionAsync(StructuredFormSuggestionPreparationRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
