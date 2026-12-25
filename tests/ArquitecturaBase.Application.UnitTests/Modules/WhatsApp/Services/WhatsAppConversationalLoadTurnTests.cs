using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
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
public sealed partial class WhatsAppConversationalLoadTurnTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Definition = Guid.Parse("0193b000-0000-7000-8000-000000000001");
    private static readonly Guid Version = Guid.Parse("0193b000-0000-7000-8000-000000000002");
    private static readonly Guid Reason = Guid.Parse("0193b000-0000-7000-8000-000000000003");
    private static readonly Guid Priority = Guid.Parse("0193b000-0000-7000-8000-000000000004");
    private static readonly Guid When = Guid.Parse("0193b000-0000-7000-8000-000000000005");
    private static readonly Guid File = Guid.Parse("0193b000-0000-7000-8000-000000000006");
    private static readonly Guid Drafted = Guid.Parse("0193b000-0000-7000-8000-000000000007");
    private const string Form = "Reporte de incidencia";
    private const string Cancelled = "Cancelé la carga de *Reporte de incidencia*. No se guardó nada.";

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
        Assert.Equal(Cancelled, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        // The form is named as Formularios reads the load, without changes.
        Assert.Empty(Assert.Single(arranged.Proposals.Requests).Changes);
    }

    [Fact]
    public async Task Cancelling_and_asking_for_something_else_interprets_the_same_message_with_the_general_catalog()
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.CancelAndAsk);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, arranged.Load.State);
        Assert.Equal(Cancelled, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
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
    public async Task A_doubt_asks_without_cancelling_and_shows_confirm_only_when_nothing_required_is_missing()
    {
        var arranged = await PendingAsync();
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Unsure);

        Assert.Equal(WhatsAppConversationalLoadState.InProgress, arranged.Load.State);
        var missingOutgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("¿Querés cancelar *Reporte de incidencia*? Si es así, decime «cancelar»", missingOutgoing.Body);
        Assert.Equal(["Alta", "Media", "Baja"], missingOutgoing.QuickReplies.Select(reply => reply.Title));

        var ready = await PendingAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        ready.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        await CompleteAsync(ready, WhatsAppConversationalLoadIntents.Unsure);
        var summaryOutgoing = Assert.Single(ready.Host.Conversation.Outgoing);
        Assert.StartsWith("¿Querés cancelar *Reporte de incidencia*?", summaryOutgoing.Body);
        Assert.Equal("Cancelar", summaryOutgoing.QuickReplies[2].Title);
    }

    [Fact]
    public async Task Another_form_asks_to_cancel_this_one_first_without_mixing_their_data()
    {
        var arranged = await PendingAsync(values: [("motivo", "Se rompió la persiana")]);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));

        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.OtherForm, (Reason, "Otra cosa", null));

        Assert.Equal((WhatsAppConversationalLoadState.InProgress, "Se rompió la persiana"), (arranged.Load.State, arranged.Load.Values["motivo"]));
        Assert.Empty(Assert.Single(arranged.Proposals.Requests).Changes);
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("Para empezar otro formulario, primero decime «cancelar» para descartar *Reporte de incidencia*", outgoing.Body);
        Assert.Equal(["Alta", "Media", "Baja"], outgoing.QuickReplies.Select(reply => reply.Title));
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

    // With Derivar off the person is told that it cannot be done, not that the assistant failed: the load stays in course and the next
    // message goes on with it.
    [Theory]
    [InlineData("es", "Desde acá no puedo pasarte con una persona. Contame qué necesitás y veo si te puedo ayudar.")]
    [InlineData("en", "I can't pass you to a person from here. Tell me what you need and I'll see if I can help.")]
    public async Task With_handoff_turned_off_asking_for_a_person_is_told_that_it_cannot_and_the_load_goes_on(string culture, string text)
    {
        var arranged = await BuildInAsync(culture);
        var agent = Agent();
        arranged.Agents.Agent = agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.DraftedReply] } };
        arranged.Host.Context.Clock.Advance(TimeSpan.FromMinutes(1));
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        await CompleteAsync(arranged with { RequestId = work.Value!.RequestId }, WhatsAppConversationalLoadIntents.HandOff);

        var contact = arranged.Host.Context.Contact;
        Assert.Equal((text, false), (Assert.Single(arranged.Host.Conversation.Outgoing).Body, arranged.Host.Conversation.Outgoing[0].IsAssistantHandoff));
        Assert.Equal((WhatsAppConversationMode.Assistant, false, (string?)null), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, arranged.Load.State);

        arranged.Host.Reader.Reference = null;
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with
        {
            Id = Guid.NewGuid(), Body = "Se rompió la persiana", OccurredAtUtc = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime,
        };
        arranged.Host.Context.Clock.Advance(TimeSpan.FromMinutes(1));
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));
        var next = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        await CompleteAsync(arranged with { RequestId = next.Value!.RequestId }, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null));

        Assert.Equal(2, arranged.Host.Conversation.Outgoing.Count);
        Assert.Equal("Se rompió la persiana", arranged.Load.Values["motivo"]);
        Assert.Equal(WhatsAppConversationMode.Assistant, contact.Mode);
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

    // Without an agent nothing answers automatically, so a person still follows (H5).
    [Fact]
    public async Task When_the_engine_fails_a_person_follows_with_the_load_paused()
    {
        var arranged = await PendingAsync();
        await FailEngineAsync(arranged);

        Assert.Equal(WhatsAppConversationMode.Manual, arranged.Host.Context.Contact.Mode);
        Assert.Equal(WhatsAppConversationalLoadState.Paused, arranged.Load.State);
    }

    // AB-432: with an agent, a failure of the engine keeps the conversation with the assistant and the load in course; the person
    // is told to write again.
    [Fact]
    public async Task With_an_agent_a_failure_of_the_engine_keeps_the_load_in_course_and_offers_a_retry()
    {
        var arranged = await PendingAsync();
        arranged.Agents.Agent = Agent();
        await FailEngineAsync(arranged);

        Assert.Equal((WhatsAppConversationMode.Assistant, false), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.NeedsPerson));
        Assert.Equal(WhatsAppConversationalLoadState.InProgress, arranged.Load.State);
        Assert.Contains("volver a intentar", Assert.Single(arranged.Host.Conversation.Outgoing).Body, StringComparison.Ordinal);
    }

    private static Task<Result> FailEngineAsync(Arranged arranged)
    {
        var outcome = arranged.Host.Assistant.Outcome.Value;
        arranged.Host.Assistant.Outcome = outcome with
        {
            RequestId = arranged.RequestId, State = "failed", Proposal = null, Proposals = [],
            Provenance = outcome.Provenance! with { ChannelId = "whatsapp-assistant" },
        };
        return arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, arranged.Host.Assistant.Outcome, Ct);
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
            WhatsAppAssistantAgentLimits.DefaultLimits);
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

    // Review of 2026-12-14: the note takes the message's next free place, and the general turn that interprets the same message again
    // answers after it, as any reply of the agent: its drafted text passes the checks of ADR 0021 and counts against the day's replies.
    [Fact]
    public async Task After_cancelling_with_words_the_general_turn_answers_the_same_message_after_the_note()
    {
        var arranged = await PendingAsync();
        arranged.Agents.Agent = Agent();
        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.CancelAndAsk);
        Assert.Equal(1, Assert.Single(arranged.Host.Requests.Rows, row => row.ActionOrdinal > 0).ActionOrdinal);
        Assert.Null(arranged.History.CountedReplies);
        var again = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.True((await AnswerGeneralAsync(arranged with { RequestId = again.Value!.RequestId }, WhatsAppAssistantAgentCapabilitySource.DraftId,
            new WhatsAppAssistantDraftPayload("own", Drafted, "Consultas generales", "Abrimos de lunes a viernes de 9 a 18.", "Pregunta el horario.", ["Horario"], []),
            new AssistantObservedRead(Guid.Empty, 1, new(WhatsAppAssistantAgentCapabilitySource.KnowledgeId, 1),
                new WhatsAppAssistantKnowledgePayload(true, [new("hours-1", "Hours", "Horario", "Lunes a viernes de 9 a 18.")], false)))).IsSuccess);

        Assert.Equal([Cancelled, "Abrimos de lunes a viernes de 9 a 18."], arranged.Host.Conversation.Outgoing.Select(outgoing => outgoing.Body));
        Assert.NotNull(arranged.Host.Conversation.Outgoing[^1].AssistantReplyJson);
        Assert.NotNull(arranged.History.CountedReplies);
    }

    // B1: with a load started from the proposal of a form after cancelling with words, its answer of several messages goes after the note.
    [Fact]
    public async Task After_cancelling_with_words_a_load_started_again_answers_in_several_messages_after_the_note()
    {
        var arranged = await PendingAsync();
        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.CancelAndAsk);
        var again = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        arranged.Host.Conversation.Load = null;
        arranged.Proposals.Made = Made(("motivo", new string('p', 1500)), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        Conversed(arranged);

        Assert.True((await ProposeFormAsync(arranged with { RequestId = again.Value!.RequestId })).IsSuccess);

        // The original message, its note and the load's answer: one place each, the note's first.
        var ordinals = arranged.Host.Requests.Rows.Select(row => row.ActionOrdinal).Order().ToArray();
        Assert.True(ordinals.Length >= 3);
        Assert.Equal(Enumerable.Range(0, ordinals.Length), ordinals);
        Assert.Equal(Cancelled, arranged.Host.Conversation.Outgoing[0].Body);
        Assert.Equal(ordinals.Length, arranged.Host.Conversation.Outgoing.Count);
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, arranged.Host.Conversation.Outgoing[^1].Kind);
    }

    // B1 (CC-D7): a form conversed starts its load with what Formularios made of the proposal's values, instead of sending its form; the
    // reference that names the form is the offer of the day.
    [Fact]
    public async Task A_proposal_of_a_form_conversed_starts_its_load_instead_of_sending_the_form()
    {
        var arranged = await BuildAsync();
        arranged.Host.Conversation.Load = null;
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));
        var prefill = Conversed(arranged);

        Assert.True((await ProposeFormAsync(arranged with { RequestId = work.Value!.RequestId })).IsSuccess);

        var load = arranged.Host.Conversation.Load!;
        Assert.Equal((prefill.Form.DefinitionId, prefill.Form.VersionId, 2L, "es"), (load.DefinitionId, load.VersionId, load.Revision, load.Culture));
        var request = Assert.Single(arranged.Proposals.Requests);
        Assert.True(request.Starting);
        Assert.Equal(prefill.Fields.Select(field => (field.FieldId, (string?)field.Value)), request.Changes.Select(change => (change.FieldId, change.Value)));
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Vamos a cargar *Reporte de incidencia*.\nFalta *Prioridad* y *Cuándo pasó*.\n\nElegí *Prioridad*.", outgoing.Body);
        Assert.Equal(prefill.Form.DefinitionId, Assert.Single(arranged.Host.Requests.Rows).DefinitionId);
        Assert.Empty(arranged.Host.Sessions.Rows);
    }

    // Review of 2026-12-14: a tap on an option of the missing question is decoded by the server, without the model and without counting as
    // an interpreted message: the option of its place in the question asked at that revision, taken as written.
    [Fact]
    public async Task A_tap_on_an_option_of_the_missing_question_is_taken_by_the_server_without_the_model()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana")]);
        var asked = Made(("motivo", "Se rompió la persiana"));
        arranged.Proposals.Then.Enqueue(asked);
        arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"));
        Tapped(arranged, arranged.Load.Revision, 0, "Alta");

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.Null(work.Value!.Operation);
        Assert.False(work.Value.ShouldSubmit);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value.RequestId, Ct)).IsSuccess);

        var change = Assert.Single(arranged.Proposals.Requests[^1].Changes);
        Assert.Equal((Priority, asked.Lines[1].Options![0].Id.ToString("D")), (change.FieldId, change.Value));
        Assert.Equal("Falta *Cuándo pasó*.\n\nDecime *Cuándo pasó*.", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        Assert.Equal((3L, "Alta", 0), (arranged.Load.Revision, arranged.Load.Values["prioridad"], arranged.Load.InterpretedCount));
    }

    // Media 8 & 10: a tap from an older revision or another question answers Replaced; a changed option title re-asks the current question
    // with its current buttons; a finished load answers its own finished text; an uncertain load answers its sealed summary.
    [Theory]
    [InlineData("revision")]
    [InlineData("field")]
    [InlineData("title")]
    [InlineData("ended")]
    [InlineData("uncertain")]
    public async Task An_old_tap_on_an_option_is_answered_according_to_the_state_of_the_load(string change)
    {
        var arranged = change == "uncertain"
            ? await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")])
            : await BuildAsync(values: [("motivo", "Se rompió la persiana")]);
        if (change == "ended") Assert.True(arranged.Load.Cancel(null, arranged.Host.Context.Clock.GetUtcNow().UtcDateTime).IsSuccess);
        if (change == "uncertain")
        {
            var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
            Assert.True(arranged.Load.BeginConfirm(2, Guid.NewGuid(), "wamid.tap", [], now, now).IsSuccess);
            Assert.True(arranged.Load.GiveUpConfirming(arranged.Load.ReceiptId, now).IsSuccess);
            arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        }
        else
        {
            arranged.Proposals.Made = Made(("motivo", "Se rompió la persiana"));
        }
        Tapped(arranged, change == "revision" ? 1 : arranged.Load.Revision, 0, change == "title" ? "Urgente" : "Alta",
            change == "field" ? Guid.NewGuid() : Priority);

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value!.RequestId, Ct)).IsSuccess);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        switch (change)
        {
            case "title":
                Assert.Equal("Falta *Prioridad* y *Cuándo pasó*.\n\nElegí *Prioridad*.", outgoing.Body);
                Assert.Equal(["Alta", "Media", "Baja"], outgoing.QuickReplies.Select(reply => reply.Title));
                break;
            case "ended":
                Assert.Equal("Cancelé la carga de *Reporte de incidencia*. No se guardó nada.", outgoing.Body);
                break;
            case "uncertain":
                Assert.Contains("Todavía no sé si se guardó la confirmación anterior", outgoing.Body);
                Assert.Equal(["Confirmar", "Cambiar algo", "Cancelar"], outgoing.QuickReplies.Select(reply => reply.Title));
                break;
            default:
                Assert.Equal("Ese resumen ya cambió. Usá los botones del último.", outgoing.Body);
                break;
        }
        Assert.Equal(2, arranged.Load.Revision);
        Assert.DoesNotContain(arranged.Proposals.Requests, request => request.Changes.Count > 0);
    }

    [Fact]
    public async Task Review_marks_persist_across_turns_match_only_whole_words_or_numbers_and_never_mark_untouched_defaults()
    {
        var arranged = await PendingAsync("En sucursal norte, así pasó el incidente 15");
        var defaultLine = new StructuredConversationLine(Guid.NewGuid(), "canal", "choice", "Canal", null, false, "General", IsDefault: true, false, null);
        var boolLine = new StructuredConversationLine(Guid.NewGuid(), "heridos", "boolean", "Heridos", null, false, "No", false, false, null);
        var yesLine = new StructuredConversationLine(Guid.NewGuid(), "aviso", "boolean", "Aviso", null, false, "Sí", false, false, null);
        var numLine = new StructuredConversationLine(Guid.NewGuid(), "piso", "decimal", "Piso", null, false, "1", false, false, null);
        var baseMade = Made(("motivo", "En sucursal norte"), ("prioridad", "Alta"));
        arranged.Proposals.Made = baseMade with
        {
            Answers = new Dictionary<string, string>(baseMade.Answers)
            {
                ["canal"] = "default-id", ["heridos"] = "false", ["aviso"] = "true", ["piso"] = "1",
            },
            Lines = [.. baseMade.Lines, defaultLine, boolLine, yesLine, numLine],
        };

        // Turn 1: «Cuándo pasó» is still missing; «Alta», «No» (not «norte»), «Sí» (not «así») and «1» (not «15») stay marked in ReviewFieldIds,
        // while «General» (IsDefault) is NOT marked.
        await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change,
            (Reason, "En sucursal norte", null), (Priority, "Alta", null), (boolLine.FieldId, "false", null),
            (yesLine.FieldId, "true", null), (numLine.FieldId, "1", null));

        Assert.Contains(Priority, arranged.Load.ReviewFieldIds);
        Assert.Contains(boolLine.FieldId, arranged.Load.ReviewFieldIds);
        Assert.Contains(yesLine.FieldId, arranged.Load.ReviewFieldIds);
        Assert.Contains(numLine.FieldId, arranged.Load.ReviewFieldIds);
        Assert.DoesNotContain(defaultLine.FieldId, arranged.Load.ReviewFieldIds);
        Assert.Contains(defaultLine.FieldId, arranged.Load.DefaultFieldIds);

        // Turn 2 fills «Cuándo pasó» without repeating «Alta»: «Alta» still shows «(revisá)» in the summary, and so does «sí, guardalo».
        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with { Id = Guid.NewGuid(), Body = "13/12/2026" };
        var turn2 = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        var fullMade = Made(("motivo", "En sucursal norte"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        arranged.Proposals.Made = fullMade with
        {
            Answers = new Dictionary<string, string>(fullMade.Answers)
            {
                ["canal"] = "default-id", ["heridos"] = "false", ["aviso"] = "true", ["piso"] = "1",
            },
            Lines = [.. fullMade.Lines, defaultLine, boolLine, yesLine, numLine],
        };
        await CompleteAsync(arranged with { RequestId = turn2.Value!.RequestId }, WhatsAppConversationalLoadIntents.Change, (When, "2026-12-13", null));

        var summary2 = Assert.Single(arranged.Host.Conversation.Outgoing).Body;
        Assert.Contains("*Prioridad:* Alta (revisá)", summary2);
        Assert.Contains("*Canal:* General (por defecto)\n", summary2);
        Assert.Contains("*Heridos:* No (revisá)", summary2);
        Assert.Contains("*Aviso:* Sí (revisá)", summary2);
        Assert.Contains("*Piso:* 1 (revisá)", summary2);

        // Turn 3 («sí, guardalo»): «(revisá)» still appears; Turn 4 («sí, prioridad alta»): literal confirmation clears «Alta»!
        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with { Id = Guid.NewGuid(), Body = "sí, prioridad alta" };
        var turn4 = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        await CompleteAsync(arranged with { RequestId = turn4.Value!.RequestId }, WhatsAppConversationalLoadIntents.Confirm);
        var summary4 = Assert.Single(arranged.Host.Conversation.Outgoing).Body;
        Assert.Contains("*Prioridad:* Alta\n", summary4);
        Assert.DoesNotContain(Priority, arranged.Load.ReviewFieldIds);
    }

    [Fact]
    public async Task Revoking_create_permission_answers_unavailable_without_changing_the_load_on_turns_and_taps()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana")]);
        arranged.Source.CanCreate = false;

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.False(work.Value!.ShouldSubmit);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value.RequestId, Ct)).IsSuccess);
        Assert.Equal("Esta respuesta ya no se puede guardar desde acá, así que no guardé nada.",
            Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        Assert.Equal(2, arranged.Load.Revision);

        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        Tapped(arranged, arranged.Load.Revision, 0, "Alta");
        var tap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, tap.Value!.RequestId, Ct)).IsSuccess);
        Assert.Equal("Esta respuesta ya no se puede guardar desde acá, así que no guardé nada.",
            Assert.Single(arranged.Host.Conversation.Outgoing).Body);
        Assert.Equal(2, arranged.Load.Revision);
    }

    [Fact]
    public async Task Starting_handles_active_loads_dual_mode_fallback_conversation_only_failure_and_queued_burst_cut()
    {
        // Baja 2: another active load asks to discard it without starting a second one.
        var withActive = await BuildAsync();
        var workActive = await withActive.Dispatch.PrepareAsync(withActive.ContactId, Ct);
        withActive.Proposals.Made = Made(("motivo", "Se rompió la persiana"));
        Conversed(withActive);
        Assert.True((await ProposeFormAsync(withActive with { RequestId = workActive.Value!.RequestId })).IsSuccess);
        Assert.StartsWith("Para empezar otro formulario, primero decime «cancelar» para descartar *Reporte de incidencia*",
            Assert.Single(withActive.Host.Conversation.Outgoing).Body);

        // Baja 3: dual-mode (Converses && SendsChannelForm) whose start exceeds 6 messages falls back to sending the Flow.
        var dual = await BuildAsync();
        dual.Host.Conversation.Load = null;
        var workDual = await dual.Dispatch.PrepareAsync(dual.ContactId, Ct);
        var tooLong = string.Join(' ', Enumerable.Repeat("palabra", 4000));
        dual.Proposals.Made = Made(("motivo", tooLong), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        Conversed(dual);
        Assert.True((await ProposeFormAsync(dual with { RequestId = workDual.Value!.RequestId })).IsSuccess);
        Assert.Null(dual.Host.Conversation.Load);
        Assert.Equal(WhatsAppConversationMode.Assistant, dual.Host.Context.Contact.Mode);
        Assert.NotEmpty(dual.Host.Sessions.Rows);

        // Baja 4: conversation-only with Made == null hands off to a person (H5).
        var convOnly = await BuildAsync();
        convOnly.Host.Conversation.Load = null;
        var workOnly = await convOnly.Dispatch.PrepareAsync(convOnly.ContactId, Ct);
        convOnly.Proposals.Made = null;
        var prefill = Conversed(convOnly);
        convOnly.Host.Forms.Prefill = prefill with { Form = prefill.Form with { SendsChannelForm = false } };
        Assert.True((await ProposeFormAsync(convOnly with { RequestId = workOnly.Value!.RequestId })).IsSuccess);
        Assert.Equal(WhatsAppConversationMode.Manual, convOnly.Host.Context.Contact.Mode);

        // Baja 10: BurstTextAsync cuts at LastQueuedOutboundAtUtc even before Meta accepts the outbound message.
        var burst = await BuildAsync("nuevo dato");
        burst.Agents.Agent = Agent();
        var latest = burst.Host.Reader.Source!.OccurredAtUtc;
        burst.History.LastQueuedOutboundAtUtc = latest.AddSeconds(-5);
        burst.History.Messages.AddRange([
            new(latest.AddSeconds(-10), WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "viejo ya respondido"),
            new(latest.AddSeconds(-3), WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "primera línea nueva"),
            new(latest, WhatsAppMessageDirection.Inbound, WhatsAppMessageOrigin.Conversation, WhatsAppMessageKind.Text, "nuevo dato"),
        ]);
        burst.Host.Context.Clock.Advance(TimeSpan.FromMinutes(1));
        var burstWork = await burst.Dispatch.PrepareAsync(burst.ContactId, Ct);
        Assert.Equal("primera línea nueva\nnuevo dato", burstWork.Value!.Operation!.Text);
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
        WhatsAppConversationalLoad Load, Guid RequestId, Outbox Outbox, FakeWhatsAppAssistantAgentReader Agents, FakeWhatsAppAssistantHistoryReader History,
        Documents Files, ConversationSource Source)
    {
        public Guid ContactId => Host.Context.Contact.Id;
    }

    private static async Task<Arranged> PendingAsync(string said = "Se rompió la persiana", params (string Key, string Value)[] values)
    {
        var arranged = await BuildAsync(said, values);
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        return arranged with { RequestId = work.Value!.RequestId };
    }

    private static Task<Arranged> BuildAsync(string said = "Se rompió la persiana", params (string Key, string Value)[] values) =>
        BuildInAsync("es", said, values);

    private static async Task<Arranged> BuildInAsync(string culture, string said = "Se rompió la persiana", params (string Key, string Value)[] values)
    {
        var host = await WhatsAppAssistantSuggestionFixture.ReadyAsync(culture);
        var agents = new FakeWhatsAppAssistantAgentReader();
        var history = new FakeWhatsAppAssistantHistoryReader();
        var clock = host.Context.Clock;
        var automatic = new WhatsAppAssistantAutomaticPolicy(WhatsAppAssistantAcceptanceFixture.Create(host), host.Reader, clock, host.Conversation,
            host.Messages, new WhatsAppAssistantTerminalFixture().Policy, new(host.Reader, agents, clock),
            WhatsAppAssistantAcceptanceFixture.CreateReply(host, agents, history));
        var contact = host.Context.Contact;
        var now = clock.GetUtcNow().UtcDateTime;
        var load = WhatsAppConversationalLoad.Start(contact.Id, Definition, Version, contact.UserId!.Value, contact.LinkRevision, culture, now, 24);
        if (values.Length > 0) Assert.True(load.Propose(values.ToDictionary(value => value.Key, value => value.Value), [], now, 24).IsSuccess);
        host.Conversation.Load = load;
        var proposals = new Proposals();
        var outbox = new Outbox();
        var settings = FakeWhatsAppSettings.With();
        // E5: the documents' reader names the load's files.
        var documents = new Documents();
        var source = new ConversationSource();
        var turns = new WhatsAppConversationalLoadTurnPolicy(new Loads(host.Conversation), new(proposals, documents),
            new(settings, agents, source), host.Conversation, host.Requests, clock, outbox);
        var dispatch = new WhatsAppAssistantDispatchService(host.Context.Policy, new(host.Reader, host.Assistant, host.Forms, clock, host.Presentation, turns),
            host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic, NullLogger<WhatsAppAssistantDispatchService>.Instance);
        host.Requests.Rows.Clear();
        host.Reader.Reference = null;
        host.Conversation.Outgoing.Clear();
        host.Reader.Source = host.Reader.Source! with { Body = said };
        contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        return new(host, dispatch, proposals, load, Guid.Empty, outbox, agents, history, documents, source);
    }

    // The last message is a tap on an option of the question asked at that revision.
    private static void Tapped(Arranged arranged, long revision, int place, string title, Guid? fieldId = null) =>
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with
        {
            Id = Guid.NewGuid(), State = WhatsAppAssistantSourceState.Ready, Document = null,
            Body = title, Kind = WhatsAppMessageKind.ButtonReply,
            ReplyId = WhatsAppConversationalLoadReplyCodec.EncodeAnswer(arranged.Load.Id, revision,
                fieldId ?? (arranged.Load.Pending is not null ? Guid.Empty : Priority), place),
        };

    // The form the fixture proposes, sealed to be loaded conversing.
    private static StructuredFormPrefillResponse Conversed(Arranged arranged)
    {
        var prefill = arranged.Host.Forms.Prefill.Value;
        arranged.Host.Forms.Prefill = prefill with { Form = prefill.Form with { Converses = true } };
        return arranged.Host.Forms.Prefill.Value;
    }

    // The general turn proposes the fixture's form, for the message's own reference (not the note it took).
    private static Task<Result> ProposeFormAsync(Arranged arranged)
    {
        var host = arranged.Host;
        host.Reader.Reference = WhatsAppAssistantSuggestionPolicy.Reference(host.Requests.Rows.Single(row => row.RequestId == arranged.RequestId));
        host.Assistant.Outcome = host.Assistant.Outcome.Value with
        {
            RequestId = arranged.RequestId,
            Proposal = new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new("forms.propose-registration", 1), new WhatsAppAssistantNoReplyPayload("not_form")),
            Proposals = [],
            Provenance = host.Assistant.Outcome.Value.Provenance! with { ChannelId = "whatsapp-assistant" },
        };
        return arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, host.Assistant.Outcome, Ct);
    }

    private static async Task<Result> AnswerGeneralAsync(Arranged arranged, string capability, AssistantCapabilityPayload payload, params AssistantObservedRead[] reads)
    {
        var host = arranged.Host;
        host.Reader.Reference = WhatsAppAssistantSuggestionPolicy.Reference(host.Requests.Rows.Single(row => row.RequestId == arranged.RequestId));
        var turn = Guid.NewGuid();
        host.Assistant.Outcome = host.Assistant.Outcome.Value with
        {
            RequestId = arranged.RequestId,
            Proposal = new AssistantObservedProposal(turn, Guid.NewGuid(), new(capability, 1), payload)
                { ObservedReads = [.. reads.Select(read => read with { TurnId = turn })] },
            Proposals = [],
            Provenance = host.Assistant.Outcome.Value.Provenance! with { ChannelId = "whatsapp-assistant" },
        };
        return await arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, host.Assistant.Outcome, Ct);
    }

    private static WhatsAppAssistantAgentRow Agent() => new(2, "es",
        new("Asistente", "Soy el asistente del negocio.", "Cercano.", "Responde consultas.", "No da precios.", new("Te paso con una persona del equipo.", null)),
        [new(Drafted, "Consultas generales", WhatsAppAssistantInputType.Any, true,
            new(WhatsAppAssistantActionKind.DraftedReply, Instructions: "Respondé breve con la información cargada."))],
        WhatsAppAssistantAgentLimits.DefaultLimits);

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
        /// <summary>What the owner makes first, before <see cref="Made"/>: the question a tap answered, read again at its revision.</summary>
        public Queue<StructuredConversationProposal> Then { get; } = new();
        public List<StructuredConversationProposalRequest> Requests { get; } = [];

        public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Then.Count > 0 ? Then.Dequeue() : Made);
        }
    }



    private sealed class ConversationSource : IStructuredConversationSource
    {
        public bool CanCreate { get; set; } = true;
        public string FormName { get; set; } = Form;

        public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
            Task.FromResult<StructuredConversationView?>(new(FormName, 0, 3, []));

        public Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredConversationSaved>>([]);

        public Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken) => Task.FromResult(CanCreate);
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
