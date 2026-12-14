using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4: the turn of a load in course through the real dispatch. The turn reads the load and proposes what the message does; the
/// server takes the values in the proposal mode, asks what is missing one question at a time and shows the summary with its buttons, in
/// up to six messages. The assistant never confirms, cancelling with words cancels and the rest goes to the general turn, a doubt asks,
/// another form asks to cancel first, and past its own cap the load goes to a person.
/// </summary>
public sealed class WhatsAppConversationalLoadTurnTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Definition = Guid.Parse("0193b000-0000-7000-8000-000000000001");
    private static readonly Guid Version = Guid.Parse("0193b000-0000-7000-8000-000000000002");
    private static readonly Guid Reason = Guid.Parse("0193b000-0000-7000-8000-000000000003");
    private static readonly Guid Priority = Guid.Parse("0193b000-0000-7000-8000-000000000004");
    private static readonly Guid When = Guid.Parse("0193b000-0000-7000-8000-000000000005");
    private static readonly Guid File = Guid.Parse("0193b000-0000-7000-8000-000000000006");
    private const string Form = "Reporte de incidencia";

    [Fact]
    public async Task A_message_with_a_load_in_course_reads_the_load_and_proposes_instead_of_the_general_catalog()
    {
        var arranged = await BuildAsync();

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        var context = work.Value!.Operation!.Context;
        Assert.Equal([WhatsAppAssistantAccessPolicy.LoadReading], context.PreloadedCapabilities);
        Assert.Equal([WhatsAppAssistantAccessPolicy.LoadProposal], context.AllowedCapabilities);
        Assert.Equal([new AssistantTerminalReference("assistant_proposal", 1)], context.AllowedTerminals);
        Assert.Equal(1, arranged.Load.InterpretedCount);
    }

    [Fact]
    public async Task Past_its_cap_of_interpreted_messages_a_person_follows_with_the_load_in_view()
    {
        var arranged = await BuildAsync();
        for (var count = 0; count < WhatsAppAssistantAgentLimits.DefaultLoadInterpreted; count++) Assert.True(arranged.Load.CountInterpreted(20));

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.Null(work.Value);
        Assert.Equal(WhatsAppConversationMode.Manual, arranged.Host.Context.Contact.Mode);
        Assert.Equal(WhatsAppConversationalLoadTurnPolicy.LimitCode, arranged.Host.Context.Contact.HandoffReasonCode);
        Assert.Equal(WhatsAppConversationalLoadState.Paused, arranged.Load.State);
        Assert.DoesNotContain(arranged.Host.Conversation.Outgoing, outgoing => !outgoing.IsAssistantHandoff);
    }

    [Fact]
    public async Task A_change_is_taken_in_another_revision_and_the_next_missing_question_is_asked_with_its_options()
    {
        var arranged = await PendingAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null))).IsSuccess);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Falta *Prioridad* y *Cuándo pasó*.\n\nElegí *Prioridad*.", outgoing.Body);
        Assert.Equal(["Alta", "Media", "Baja"], outgoing.QuickReplies.Select(reply => reply.Title));
        // AB-367: asking what is missing says no value of the form.
        Assert.False(outgoing.CarriesLoadValues);
        Assert.All(outgoing.QuickReplies, reply => Assert.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, reply.Id));
        Assert.Equal(2, arranged.Load.Revision);
        Assert.Equal("Se rompió la persiana", arranged.Load.Values["motivo"]);
        Assert.Equal(WhatsAppAssistantRequestState.Sent, Assert.Single(arranged.Host.Requests.Rows).State);
        // The load's messages are no replies of the day: they carry no reply of the agent.
        Assert.Null(outgoing.AssistantReplyJson);
    }

    [Fact]
    public async Task With_nothing_missing_the_summary_goes_with_the_buttons_of_the_new_revision()
    {
        var arranged = await PendingAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (When, "2026-12-13", "ayer"));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("*Reporte de incidencia* · revisá antes de confirmar", outgoing.Body);
        Assert.Equal(["Confirmar", "Cambiar algo", "Cancelar"], outgoing.QuickReplies.Select(reply => reply.Title));
        // AB-367: the summary says what was read, so the chat hides it without formrecords.read.
        Assert.True(outgoing.CarriesLoadValues);
        Assert.All(outgoing.QuickReplies, reply =>
        {
            Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(reply.Id, out var loadId, out var revision, out _));
            Assert.Equal((arranged.Load.Id, 2L), (loadId, revision));
        });
    }

    [Fact]
    public async Task A_value_not_taken_is_said_with_its_reason_the_rest_is_kept_and_its_question_asked_again()
    {
        var arranged = await PendingAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana")) with { Problems = [new(Priority, "Forms.Record.AmbiguousOption")] };

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null), (Priority, "a", null));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("No tomé lo que dijiste para *Prioridad*. Puede ser más de una de sus opciones.\nFalta *Prioridad* y *Cuándo pasó*.", outgoing.Body);
        Assert.EndsWith("Elegí *Prioridad*.", outgoing.Body);
        Assert.Equal("Se rompió la persiana", arranged.Load.Values["motivo"]);
    }

    [Theory]
    [InlineData("Se rompió la persiana, es urgente", "(revisá: dijiste «urgente»)")]
    [InlineData("Se rompió la persiana, es URGENTE", "(revisá)")]
    public async Task A_deduced_value_repeats_the_words_only_as_the_person_wrote_them(string said, string mark)
    {
        var arranged = await PendingAsync(said, ("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", "urgente"));

        Assert.Contains("*Prioridad:* Alta " + mark, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task Saying_to_save_it_shows_the_same_summary_again_and_never_confirms()
    {
        var arranged = await PendingAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var receipt = arranged.Load.ReceiptId;
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Confirm);

        Assert.Equal((WhatsAppConversationalLoadState.InProgress, receipt, 2L), (arranged.Load.State, arranged.Load.ReceiptId, arranged.Load.Revision));
        Assert.Null(arranged.Load.RecordId);
        var buttons = Assert.Single(arranged.Host.Conversation.Outgoing).QuickReplies;
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(buttons[0].Id, out _, out var revision, out var action));
        Assert.Equal((2L, WhatsAppConversationalLoadReplyCodec.Confirm), (revision, action));
    }

    [Fact]
    public async Task After_a_refused_receipt_saying_to_save_it_shows_the_summary_as_another_revision()
    {
        var arranged = await PendingAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.BeginConfirm(2, Guid.NewGuid(), "wamid.tap", [], now, now).IsSuccess);
        Assert.True(arranged.Load.Reject(arranged.Load.ReceiptId, "Forms.Record.InvalidResponse", null, null, now).IsSuccess);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Confirm);

        Assert.Equal((3L, false), (arranged.Load.Revision, arranged.Load.ReceiptSpent));
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(Assert.Single(arranged.Host.Conversation.Outgoing).QuickReplies[0].Id, out _, out var revision, out _));
        Assert.Equal(3L, revision);
    }

    [Fact]
    public async Task Cancelling_with_words_cancels_the_load_and_says_so()
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Cancel);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, arranged.Load.State);
        Assert.Equal("Listo: cancelé la carga y no guardé nada.", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        Assert.Empty(arranged.Proposals.Requests);
    }

    [Fact]
    public async Task Cancelling_and_asking_for_something_else_interprets_the_same_message_with_the_general_catalog()
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.CancelAndAsk);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, arranged.Load.State);
        Assert.Equal("Listo: cancelé la carga y no guardé nada.", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        var first = arranged.Host.Requests.Rows.Single(row => row.ActionOrdinal == 0);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, first.State);
        Assert.NotEqual(arranged.RequestId, first.RequestId);
        var again = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.Equal(first.RequestId, again.Value!.RequestId);
        Assert.Equal(new WhatsAppInboundPending(arranged.ContactId), Assert.Single(arranged.Outbox.Published));
        Assert.DoesNotContain(WhatsAppAssistantAccessPolicy.LoadProposal, again.Value.Operation!.Context.AllowedCapabilities);
        Assert.True(again.Value.ShouldSubmit);
    }

    [Fact]
    public async Task A_doubt_asks_without_cancelling()
    {
        var arranged = await PendingAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Unsure);

        Assert.Equal(WhatsAppConversationalLoadState.InProgress, arranged.Load.State);
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("¿Querés cancelar *Reporte de incidencia*?", outgoing.Body);
        Assert.Equal("Cancelar", outgoing.QuickReplies[2].Title);
    }

    [Fact]
    public async Task Another_form_asks_to_cancel_this_one_first_without_mixing_their_data()
    {
        var arranged = await PendingAsync(values: [("motivo", "Se rompió la persiana")]);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.OtherForm, (Reason, "Otra cosa", null));

        Assert.Equal((WhatsAppConversationalLoadState.InProgress, "Se rompió la persiana"), (arranged.Load.State, arranged.Load.Values["motivo"]));
        Assert.Empty(Assert.Single(arranged.Proposals.Requests).Changes);
        Assert.StartsWith("Para empezar otro formulario, primero cancelá *Reporte de incidencia*", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task A_long_summary_goes_in_up_to_six_messages_with_the_buttons_last()
    {
        var arranged = await PendingAsync();
        var long1 = string.Join(' ', Enumerable.Repeat("palabra", 2400));
        arranged.Proposals.Made = Made(("motivo", long1), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, long1, null));

        var outgoing = arranged.Host.Conversation.Outgoing;
        Assert.Equal(6, outgoing.Count);
        Assert.All(outgoing.Take(5), message => Assert.Equal(WhatsAppOutgoingMessageKind.Text, message.Kind));
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, outgoing[^1].Kind);
        Assert.Equal([0, 1, 2, 3, 4, 5], arranged.Host.Requests.Rows.Select(row => row.ActionOrdinal).Order());
        Assert.All(arranged.Host.Requests.Rows, row => Assert.Equal(WhatsAppAssistantRequestState.Sent, row.State));
    }

    [Fact]
    public async Task Asking_for_a_person_hands_off_with_the_load_paused()
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.HandOff);

        Assert.Equal(WhatsAppConversationMode.Manual, arranged.Host.Context.Contact.Mode);
        Assert.Equal(WhatsAppConversationalLoadTurnPolicy.PersonCode, arranged.Host.Context.Contact.HandoffReasonCode);
        Assert.Equal(WhatsAppConversationalLoadState.Paused, arranged.Load.State);
    }

    [Fact]
    public async Task Taken_over_by_a_person_the_turn_answers_nothing_and_the_load_waits()
    {
        var arranged = await PendingAsync();
        arranged.Host.Context.Contact.ChangeMode(WhatsAppConversationMode.Manual, arranged.Host.Context.Operator.Id, arranged.Host.Context.Clock.GetUtcNow().UtcDateTime);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null));

        Assert.Empty(arranged.Host.Conversation.Outgoing);
        Assert.Equal((1L, 0), (arranged.Load.Revision, arranged.Load.Values.Count));
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, Assert.Single(arranged.Host.Requests.Rows).State);
    }

    [Fact]
    public async Task When_the_engine_fails_a_person_follows_with_the_load_paused()
    {
        var arranged = await PendingAsync();
        var outcome = arranged.Host.Assistant.Outcome.Value;
        arranged.Host.Assistant.Outcome = outcome with
        {
            RequestId = arranged.RequestId, State = "failed", Proposal = null, Proposals = [],
            Provenance = outcome.Provenance! with { ChannelId = "whatsapp-assistant" },
        };

        await arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, arranged.Host.Assistant.Outcome, Ct);

        Assert.Equal(WhatsAppConversationMode.Manual, arranged.Host.Context.Contact.Mode);
        Assert.Equal(WhatsAppConversationalLoadState.Paused, arranged.Load.State);
    }

    [Fact]
    public async Task A_proposal_on_a_revision_that_changed_answers_nothing()
    {
        var arranged = await PendingAsync();
        var read = arranged.Load.Revision;
        Assert.True(arranged.Load.Propose(new Dictionary<string, string> { ["motivo"] = "Otra" }, [], arranged.Host.Context.Clock.GetUtcNow().UtcDateTime, 24).IsSuccess);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, read, (Reason, "Se rompió la persiana", null));

        Assert.Empty(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Otra", arranged.Load.Values["motivo"]);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, Assert.Single(arranged.Host.Requests.Rows).State);
    }

    [Fact]
    public async Task Back_with_the_assistant_a_paused_load_goes_on_with_its_own_turn()
    {
        var arranged = await BuildAsync();
        Assert.True(arranged.Load.Pause());

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.Equal(WhatsAppConversationalLoadState.InProgress, arranged.Load.State);
        Assert.Equal([WhatsAppAssistantAccessPolicy.LoadProposal], work.Value!.Operation!.Context.AllowedCapabilities);
    }

    [Fact]
    public async Task With_its_receipt_uncertain_a_change_is_not_taken_and_the_summary_shows_the_load_as_it_was_sealed()
    {
        var arranged = await UncertainAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Baja", "baja"));

        Assert.Empty(Assert.Single(arranged.Proposals.Requests).Changes);
        Assert.Equal((2L, true, "Alta"), (arranged.Load.Revision, arranged.Load.ReceiptUncertain, arranged.Load.Values["prioridad"]));
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("Todavía no sé si se guardó la confirmación anterior, así que no cambio nada. Tocá «Confirmar» para terminarla "
            + "o pedí hablar con una persona.\n\n*Reporte de incidencia* · revisá antes de confirmar", outgoing.Body);
        Assert.DoesNotContain("(cambió)", outgoing.Body);
        Assert.True(WhatsAppConversationalLoadReplyCodec.TryParse(outgoing.QuickReplies[0].Id, out _, out var revision, out _));
        Assert.Equal(2L, revision);
    }

    [Fact]
    public async Task Cancelling_with_words_with_its_receipt_uncertain_does_not_promise_that_nothing_was_saved()
    {
        var arranged = await UncertainAsync();

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Cancel);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, arranged.Load.State);
        Assert.Equal("Cancelé la carga. La confirmación anterior no terminó: la respuesta puede haberse guardado; revisala en la app.",
            Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Theory]
    [InlineData("photo")]
    [InlineData("document")]
    public async Task A_required_question_of_files_without_one_is_asked_and_the_summary_waits_for_it(string type)
    {
        var arranged = await PendingAsync();
        var made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = made with { Lines = [.. made.Lines, new(File, "comprobante", type, "Comprobante", null, true, null, false, false, null)] };

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Falta *Comprobante*.\n\nMandame *Comprobante* por acá.", outgoing.Body);
        Assert.Empty(outgoing.QuickReplies);
    }

    [Fact]
    public async Task A_value_that_is_not_as_the_person_wrote_it_is_marked_to_check_even_without_the_words_it_came_from()
    {
        var arranged = await PendingAsync("Se rompió la persiana, es urgente", ("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", null));

        Assert.Contains("*Prioridad:* Alta (revisá)", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task A_value_as_the_person_wrote_it_is_not_marked_to_check()
    {
        var arranged = await PendingAsync("La prioridad es alta", ("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", null));

        var body = Assert.Single(arranged.Host.Conversation.Outgoing).Body;
        Assert.Contains("*Prioridad:* Alta\n", body);
        Assert.DoesNotContain("revisá)", body);
    }

    [Fact]
    public async Task A_deduced_value_that_replaces_another_says_both_that_it_changed_and_to_check_it()
    {
        var arranged = await PendingAsync("Es urgente", ("motivo", "Se rompió la persiana"), ("prioridad", "Media"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "Alta", "urgente"));

        Assert.Contains("*Prioridad:* Alta (cambió) (revisá: dijiste «urgente»)", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task An_answer_longer_than_six_messages_goes_to_a_person_with_the_load_as_it_was()
    {
        var arranged = await PendingAsync();
        var longest = string.Join(' ', Enumerable.Repeat("palabra", 4000));
        arranged.Proposals.Made = Made(("motivo", longest), ("prioridad", "Alta"), ("cuando", "13/12/2026"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, longest, null));

        Assert.Equal(WhatsAppConversationMode.Manual, arranged.Host.Context.Contact.Mode);
        Assert.Equal((1L, 0), (arranged.Load.Revision, arranged.Load.Values.Count));
        Assert.DoesNotContain(arranged.Host.Conversation.Outgoing, outgoing => !outgoing.IsAssistantHandoff);
    }

    [Fact]
    public async Task With_an_agent_the_turn_of_the_load_reads_every_message_not_answered_since_the_last_answer()
    {
        var arranged = await BuildAsync("es urgente");
        arranged.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            new(WhatsAppAssistantActionKind.NoReply), WhatsAppAssistantAgentLimits.DefaultLimits);
        var latest = arranged.Host.Reader.Source!.OccurredAtUtc;
        arranged.History.Messages.AddRange([
            new(latest.AddMinutes(-9), WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "Hola"),
            new(latest.AddMinutes(-8), WhatsAppMessageDirection.Outbound, WhatsAppMessageOrigin.Assistant, WhatsAppMessageKind.Text, "Falta *Qué pasó*."),
            new(latest.AddSeconds(-10), WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "Se rompió la persiana"),
            new(latest, WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "es urgente"),
        ]);
        arranged.Host.Context.Clock.Advance(TimeSpan.FromMinutes(1));

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.Equal("Se rompió la persiana\nes urgente", work.Value!.Operation!.Text);
    }

    // A confirmation that gave up without knowing whether it was saved: the load paused with its receipt, back with the assistant.
    private static async Task<Arranged> UncertainAsync()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.BeginConfirm(2, Guid.NewGuid(), "wamid.tap", [], now, now).IsSuccess);
        Assert.True(arranged.Load.GiveUpConfirming(arranged.Load.ReceiptId, now).IsSuccess);
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        return arranged with { RequestId = work.Value!.RequestId };
    }

    private sealed record Arranged(WhatsAppAssistantSuggestionFixture Host, WhatsAppAssistantDispatchService Dispatch, Proposals Proposals,
        WhatsAppConversationalLoad Load, Guid RequestId, Outbox Outbox, FakeWhatsAppAssistantAgentReader Agents, FakeWhatsAppAssistantHistoryReader History)
    {
        public Guid ContactId => Host.Context.Contact.Id;
    }

    private static async Task<Arranged> PendingAsync(string said = "Se rompió la persiana", params (string Key, string Value)[] values)
    {
        var arranged = await BuildAsync(said, values);
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        return arranged with { RequestId = work.Value!.RequestId };
    }

    private static async Task<Arranged> BuildAsync(string said = "Se rompió la persiana", params (string Key, string Value)[] values)
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync();
        var agents = new FakeWhatsAppAssistantAgentReader();
        var history = new FakeWhatsAppAssistantHistoryReader();
        var clock = host.Context.Clock;
        var automatic = new WhatsAppAssistantAutomaticPolicy(WhatsAppAssistantAcceptanceFixture.Create(host), host.Reader, clock, host.Conversation,
            host.Messages, new WhatsAppAssistantTerminalFixture().Policy, new(host.Reader, agents, clock),
            WhatsAppAssistantAcceptanceFixture.CreateReply(host, agents, history));
        var contact = host.Context.Contact;
        var now = clock.GetUtcNow().UtcDateTime;
        var load = WhatsAppConversationalLoad.Start(contact.Id, Definition, Version, contact.UserId!.Value, contact.LinkRevision, "es", now, 24);
        if (values.Length > 0) Assert.True(load.Propose(values.ToDictionary(value => value.Key, value => value.Value), [], now, 24).IsSuccess);
        host.Conversation.Load = load;
        var proposals = new Proposals();
        var outbox = new Outbox();
        var settings = FakeWhatsAppSettings.With();
        // Without files the documents' reader is never asked.
        var turns = new WhatsAppConversationalLoadTurnPolicy(new Loads(host.Conversation), new(proposals, null!),
            host.Conversation, host.Requests, settings, agents, clock, outbox);
        var dispatch = new WhatsAppAssistantDispatchService(host.Context.Policy, new(host.Reader, host.Assistant, host.Forms, clock, host.Presentation, turns),
            host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic, NullLogger<WhatsAppAssistantDispatchService>.Instance);
        host.Requests.Rows.Clear();
        host.Reader.Reference = null;
        host.Conversation.Outgoing.Clear();
        host.Reader.Source = host.Reader.Source! with { Body = said };
        contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        return new(host, dispatch, proposals, load, Guid.Empty, outbox, agents, history);
    }

    private static Task<Result> CompleteAsync(Arranged arranged, string intent, params (Guid FieldId, string? Value, string? Heard)[] changes) =>
        CompleteAsync(arranged, intent, arranged.Load.Revision, changes);

    private static async Task<Result> CompleteAsync(Arranged arranged, string intent, long revision, params (Guid FieldId, string? Value, string? Heard)[] changes)
    {
        var host = arranged.Host;
        var outcome = host.Assistant.Outcome.Value;
        var payload = new WhatsAppConversationalLoadProposalPayload(arranged.Load.Id, revision, intent,
            [.. changes.Select(change => new WhatsAppConversationalLoadProposedChange(change.FieldId, change.Value, change.Heard))]);
        host.Assistant.Outcome = outcome with
        {
            RequestId = arranged.RequestId,
            Proposal = new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), WhatsAppAssistantAccessPolicy.LoadProposal, payload),
            Proposals = [],
            Provenance = outcome.Provenance! with { ChannelId = "whatsapp-assistant" },
        };
        return await arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, host.Assistant.Outcome, Ct);
    }

    // What Formularios makes of the load: the three questions of the example, with the values given as the summary shows them.
    private static StructuredConversationProposal Made(params (string Key, string Display)[] values)
    {
        string? Shown(string key) => values.FirstOrDefault(value => value.Key == key).Display;
        StructuredConversationOption[] options = [new(Guid.NewGuid(), "Alta"), new(Guid.NewGuid(), "Media"), new(Guid.NewGuid(), "Baja")];
        return new(new(Form, []), values.ToDictionary(value => value.Key, value => value.Display),
            [
                new(Reason, "motivo", "shortText", "Qué pasó", null, true, Shown("motivo"), false, false, null),
                new(Priority, "prioridad", "choice", "Prioridad", null, true, Shown("prioridad"), false, false, options),
                new(When, "cuando", "date", "Cuándo pasó", null, true, Shown("cuando"), false, false, null),
            ], []);
    }

    private sealed class Outbox : IMessageOutbox
    {
        public List<object> Published { get; } = [];

        public void Publish<TMessage>(TMessage message) where TMessage : class => Published.Add(message);

        public void Schedule<TMessage>(TMessage message, DateTimeOffset at) where TMessage : class => throw new NotSupportedException();
    }

    private sealed class Proposals : IStructuredConversationProposalSource
    {
        public StructuredConversationProposal? Made { get; set; } = WhatsAppConversationalLoadTurnTests.Made();
        public List<StructuredConversationProposalRequest> Requests { get; } = [];

        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Made);
        }
    }

    private sealed class Loads(WhatsAppAssistantSuggestionFixture.Conversations conversations) : IWhatsAppConversationalLoadReader
    {
        public Task<WhatsAppConversationalLoadRow?> FindActiveAsync(Guid contactId, CancellationToken cancellationToken) =>
            Task.FromResult(conversations.Load is { IsActive: true } load ? WhatsAppConversationalLoadRow.From(load) : null);

        public Task<WhatsAppConversationalLoadCaptureRow?> FindConfirmingAsync(Guid contactId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListConfirmingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListExpiredContactsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
