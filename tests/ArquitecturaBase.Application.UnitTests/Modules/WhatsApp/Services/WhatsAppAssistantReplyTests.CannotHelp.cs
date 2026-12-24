using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// I4 and CO4-B (AB-352): a turn sealed with whatsapp.reply@2 or whatsapp.draft-reply@2, which the next version offers, closes whole
/// here; one sealed with the first versions closes as it always did.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private static readonly AssistantCapabilityReference ReplyV2 = new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2);
    private static readonly AssistantCapabilityReference DraftV2 = new(WhatsAppAssistantAgentCapabilitySource.DraftId, 2);
    private static readonly WhatsAppAssistantReplyPayload CannotHelp = Fixed("cannotHelp");
    private static readonly WhatsAppAssistantReplyPayload Requested = new("handoff", "fallback", null, null, "Pide una persona.", null, null, "requested", null);
    private static WhatsAppAssistantReplyPayload ExactHours => new("exactText", "own", Hours, "Pregunta por el horario", "Pregunta el horario.",
        "Un texto anterior", null, null, null);
    private const string NoHandoffNotice = "Desde acá no puedo pasarte con una persona. Contame qué necesitás y veo si te puedo ayudar.";

    [Theory]
    [InlineData("Abrimos de lunes a viernes de 9 a 18.", "Horario")]
    [InlineData("No sé contestarte sobre el clima. Te puedo ayudar con los horarios.", null)]
    public async Task A_draft_without_a_case_goes_out_and_stays_with_the_assistant(string text, string? used)
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, DraftV2, new WhatsAppAssistantDraftPayload("fallback", null, null, text, "No encaja en ningún caso.",
            used is null ? [] : [used], []), Knowledge("Lunes a viernes de 9 a 18."));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((text, false), (outgoing.Body, outgoing.IsAssistantHandoff));
        var record = Record(outgoing);
        Assert.Equal((WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback, (Guid?)null), (record.Kind, record.CaseSource, record.CaseId));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    // The first draft without a case was never valid; a second one that fails its checks, or with drafting turned off, hands off as today.
    [Theory]
    [InlineData(1, "Abrimos de 9 a 18.", true)]
    [InlineData(2, "Escribinos a https://otro.example.com.", true)]
    [InlineData(2, "Abrimos de 9 a 18.", false)]
    public async Task A_draft_without_a_case_that_does_not_pass_hands_off(int version, string text, bool drafts)
    {
        var arranged = await PendingAsync(drafts ? null : Without(WhatsAppAssistantActionKind.DraftedReply));

        await CompleteAsync(arranged, DraftV2 with { Version = version },
            new WhatsAppAssistantDraftPayload("fallback", null, null, text, "No encaja en ningún caso.", [], []));

        Assert.True(Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff);
        Assert.Equal("replyNotAllowed", arranged.Host.Context.Contact.HandoffReasonCode);
    }

    [Theory]
    [InlineData("cannotHelp", "No sé contestarte sobre eso. Te puedo ayudar con:")]
    [InlineData("greeting", "¡Hola! Te puedo ayudar con:")]
    public async Task A_fixed_text_names_everything_this_person_can_use(string kind, string opening)
    {
        var arranged = await EverythingAsync();

        Assert.True((await CompleteAsync(arranged, ReplyV2, Fixed(kind))).IsSuccess);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal(opening + "\n• Registro de visita\n• Parte diario\n• Consultas de datos\n• Información del negocio\n• Hablar con una persona", outgoing.Body);
        Assert.False(outgoing.IsAssistantHandoff);
        var record = Record(outgoing);
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Fallback, (Guid?)null, "No encaja en ningún caso."),
            (record.Kind, record.CaseSource, record.CaseId, record.Reason));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    [Theory]
    [InlineData("cannotHelp", "I can't answer that. I can help you with:")]
    [InlineData("greeting", "Hi! I can help you with:")]
    public async Task A_fixed_text_goes_in_the_language_of_the_conversation(string kind, string opening)
    {
        var arranged = await EverythingAsync();
        var context = arranged.Host.Context;
        var proposal = new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), ReplyV2, Fixed(kind));

        var texts = await context.CannotHelp(arranged.Host.Forms, arranged.Agents).ListTextsAsync([proposal], context.Subject.Id, "en", Ct);

        Assert.Equal(opening + "\n• Registro de visita\n• Parte diario\n• Data questions\n• Business information\n• Talking to a person", texts[kind]);
    }

    [Fact]
    public async Task A_fixed_text_leaves_out_what_this_person_cannot_use()
    {
        var arranged = await EverythingAsync();
        var subject = arranged.Host.Context.Subject.Id;
        // The forms are another account's, the reports need a permission this one lost and the business loaded nothing yet.
        arranged.Host.Forms.Offerable[Guid.NewGuid()] = arranged.Host.Forms.Offerable[subject];
        arranged.Host.Forms.Offerable.Remove(subject);
        arranged.Host.Context.Permissions.Permissions[subject] = [];
        arranged.Host.Context.Knowledge.Facts.Clear();

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        Assert.Equal("No sé contestarte sobre eso. Te puedo ayudar con:\n• Hablar con una persona", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    // «Responder con la información del negocio» turned off in Límites: neither a data question nor the business information is answered.
    [Fact]
    public async Task With_drafting_turned_off_a_fixed_text_offers_only_what_still_works()
    {
        var arranged = await EverythingAsync(Without(WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantActionKind.Handoff));

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        Assert.Equal("No sé contestarte sobre eso. Te puedo ayudar con:\n• Registro de visita\n• Parte diario", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Theory]
    [InlineData("cannotHelp", "No sé contestarte sobre eso. Contámelo de otra forma y veo si te puedo ayudar.")]
    [InlineData("greeting", "¡Hola! ¿En qué te puedo ayudar?")]
    public async Task With_nothing_to_offer_a_fixed_text_has_no_list(string kind, string expected)
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteAsync(arranged, ReplyV2, Fixed(kind));

        Assert.Equal(expected, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task A_fixed_text_fits_one_message_and_keeps_what_is_not_a_form()
    {
        var arranged = await EverythingAsync();
        arranged.Host.Forms.Offerable[arranged.Host.Context.Subject.Id] =
            [.. Enumerable.Range(1, 100).Select(index => new StructuredAssistantFormRow(Guid.NewGuid(), new string('a', 116) + index, "Cuando lo pide."))];

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        var body = Assert.Single(arranged.Host.Conversation.Outgoing).Body!;
        Assert.InRange(body.Length, 3000, WhatsAppMessage.MaxBodyLength);
        Assert.EndsWith("• Consultas de datos\n• Información del negocio\n• Hablar con una persona", body, StringComparison.Ordinal);
    }

    // The list goes out once, and the rest of the reply with it: «no sé» stays when a greeting came too, because it answers something.
    [Theory]
    [InlineData("cannotHelp", "cannotHelp", "No sé")]
    [InlineData("greeting", "greeting", "¡Hola!")]
    [InlineData("greeting", "cannotHelp", "No sé")]
    [InlineData("cannotHelp", "greeting", "No sé")]
    public async Task Two_fixed_texts_send_one_message_and_keep_the_rest_of_the_reply(string first, string second, string opening)
    {
        var arranged = await PendingAsync();

        Assert.True((await CompleteManyAsync(arranged, (ReplyV2, Fixed(first)), (ReplyV2, ExactHours), (ReplyV2, Fixed(second)))).IsSuccess);

        var outgoing = arranged.Host.Conversation.Outgoing;
        Assert.Equal(2, outgoing.Count);
        Assert.Single(outgoing, message => message.Body == "Abrimos de 9 a 18.");
        Assert.StartsWith(opening, Assert.Single(outgoing, message => message.Body != "Abrimos de 9 a 18.").Body, StringComparison.Ordinal);
        Assert.Equal([(1, 2), (2, 2)], outgoing.Select(message => (Record(message).Ordinal, Record(message).Count)));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    [Fact]
    public async Task A_person_asked_without_a_case_hands_off_with_its_own_reason()
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, ReplyV2, Requested);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal(("Te paso con una persona del equipo.", true), (outgoing.Body, outgoing.IsAssistantHandoff));
        var contact = arranged.Host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Manual, true, "requested"), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
        Assert.Equal((WhatsAppAssistantCaseSource.Fallback, "requested"), (Record(outgoing).CaseSource, Record(outgoing).HandoffReasonCode));
    }

    [Fact]
    public async Task With_handoff_turned_off_asking_for_a_person_gets_a_notice_and_the_assistant_goes_on()
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteManyAsync(arranged, (ReplyV2, Requested), (ReplyV2, ExactHours));

        Assert.Equal([NoHandoffNotice, "Abrimos de 9 a 18."], arranged.Host.Conversation.Outgoing.Select(message => message.Body));
        Assert.All(arranged.Host.Conversation.Outgoing, message => Assert.False(message.IsAssistantHandoff));
        var contact = arranged.Host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
    }

    [Fact]
    public async Task A_person_asked_for_twice_hands_off_once()
    {
        var arranged = await PendingAsync();

        await CompleteManyAsync(arranged, (ReplyV2, Requested), (ReplyV2, Requested));

        Assert.True(Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff);
        Assert.Equal("requested", arranged.Host.Context.Contact.HandoffReasonCode);
    }

    [Fact]
    public async Task With_handoff_turned_off_a_person_asked_for_twice_gets_one_notice_and_the_rest_of_the_reply()
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteManyAsync(arranged, (ReplyV2, Requested), (ReplyV2, ExactHours), (ReplyV2, Requested));

        var outgoing = arranged.Host.Conversation.Outgoing;
        Assert.Equal([NoHandoffNotice, "Abrimos de 9 a 18."], outgoing.Select(message => message.Body));
        Assert.Equal([(1, 2), (2, 2)], outgoing.Select(message => (Record(message).Ordinal, Record(message).Count)));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    // Asking for a person wins over a greeting or a «no sé» of the same reply, in any order.
    [Theory]
    [InlineData("greeting", true, true)]
    [InlineData("greeting", false, true)]
    [InlineData("cannotHelp", true, true)]
    [InlineData("cannotHelp", false, true)]
    [InlineData("greeting", true, false)]
    [InlineData("cannotHelp", false, false)]
    public async Task A_person_asked_with_a_fixed_text_is_the_whole_reply(string kind, bool personFirst, bool allowed)
    {
        var arranged = await PendingAsync(allowed ? null : Without(WhatsAppAssistantActionKind.Handoff));
        (AssistantCapabilityReference, AssistantCapabilityPayload) person = (ReplyV2, Requested), text = (ReplyV2, Fixed(kind));

        await CompleteManyAsync(arranged, personFirst ? [person, text] : [text, person]);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((allowed, allowed ? "Te paso con una persona del equipo." : NoHandoffNotice), (outgoing.IsAssistantHandoff, outgoing.Body));
        var contact = arranged.Host.Context.Contact;
        Assert.Equal((allowed ? WhatsAppConversationMode.Manual : WhatsAppConversationMode.Assistant, allowed ? "requested" : null), (contact.Mode, contact.HandoffReasonCode));
    }

    [Fact]
    public async Task A_person_asked_with_another_action_still_does_not_pass()
    {
        var arranged = await PendingAsync();

        await CompleteManyAsync(arranged, (ReplyV2, Fixed("greeting")), (ReplyV2, Requested), (ReplyV2, ExactHours));

        Assert.True(Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff);
        Assert.Equal("replyNotAllowed", arranged.Host.Context.Contact.HandoffReasonCode);
    }

    [Theory]
    [InlineData("cannotHelp", 9, false)]
    [InlineData("cannotHelp", 10, true)]
    [InlineData("greeting", 9, false)]
    [InlineData("greeting", 10, true)]
    public async Task A_fixed_text_counts_against_the_daily_replies(string kind, int today, bool handsOff)
    {
        var arranged = await PendingAsync();
        arranged.History.Replies = today;

        await CompleteAsync(arranged, ReplyV2, Fixed(kind));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((handsOff, handsOff ? "dailyReplyLimit" : null), (outgoing.IsAssistantHandoff, Record(outgoing).HandoffReasonCode));
    }

    [Theory]
    [InlineData(9, NoHandoffNotice)]
    [InlineData(10, "Se alcanzó el límite de hoy. Podés volver a intentar mañana en este chat.")]
    public async Task The_notice_without_handoff_counts_against_the_daily_replies(int today, string expected)
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));
        arranged.History.Replies = today;

        await CompleteAsync(arranged, ReplyV2, Requested);

        Assert.Equal(expected, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    // What both versions share closes the same way.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Both_versions_of_the_reply_close_a_turn_the_same_way(int version)
    {
        var reply = ReplyV2 with { Version = version };
        var exact = await PendingAsync();
        await CompleteAsync(exact, reply, ExactHours);
        Assert.Equal("Abrimos de 9 a 18.", Assert.Single(exact.Host.Conversation.Outgoing).Body);

        var question = await PendingAsync();
        await CompleteAsync(question, reply, new WhatsAppAssistantReplyPayload("askButtons", "own", Question, "Quiere registrar una visita", "Quiere registrar.", "¿Registrar?", [], null, null));
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, Assert.Single(question.Host.Conversation.Outgoing).Kind);

        var silent = await PendingAsync();
        await CompleteAsync(silent, reply, new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Es un saludo de cierre.", null, null, null, null));
        Assert.Empty(silent.Host.Conversation.Outgoing);
        Assert.Equal(WhatsAppAssistantRequestState.NoReply, Assert.Single(silent.Host.Requests.Rows).State);

        foreach (var (source, id, code) in new (string, Guid?, string)[] { ("fallback", null, "blockedTopic"), ("own", Person, "case") })
        {
            var handoff = await PendingAsync();
            await CompleteAsync(handoff, reply, new WhatsAppAssistantReplyPayload("handoff", source, id, null, "Motivo.", "Te paso", null, code, null));
            Assert.True(Assert.Single(handoff.Host.Conversation.Outgoing).IsAssistantHandoff);
            Assert.Equal((WhatsAppConversationMode.Manual, code), (handoff.Host.Context.Contact.Mode, handoff.Host.Context.Contact.HandoffReasonCode));
        }
    }

    // «unknown» left with the first version, which still closes with it; what only the second one has does not pass as the first.
    [Theory]
    [InlineData(1, "handoff", "unknown", "unknown")]
    [InlineData(2, "handoff", "unknown", "replyNotAllowed")]
    [InlineData(1, "handoff", "requested", "replyNotAllowed")]
    [InlineData(1, "cannotHelp", null, "replyNotAllowed")]
    [InlineData(1, "greeting", null, "replyNotAllowed")]
    public async Task Each_version_closes_only_with_what_it_has(int version, string kind, string? code, string expected)
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, ReplyV2 with { Version = version },
            new WhatsAppAssistantReplyPayload(kind, "fallback", null, null, "Motivo.", null, null, code, null));

        Assert.True(Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff);
        Assert.Equal(expected, arranged.Host.Context.Contact.HandoffReasonCode);
    }

    private static WhatsAppAssistantReplyPayload Fixed(string kind) => new(kind, "fallback", null, null, "No encaja en ningún caso.", null, null, null, null);

    private static WhatsAppAssistantReplyRecord Record(WhatsAppOutgoingMessage outgoing) => WhatsAppAssistantReplyRecordCodec.Parse(outgoing.AssistantReplyJson)!;

    private static WhatsAppAssistantAgentRow Without(params WhatsAppAssistantActionKind[] kinds)
    {
        var agent = Agent();
        return agent with { Limits = agent.Limits with { AllowedActions = [.. agent.Limits.AllowedActions.Except(kinds)] } };
    }

    private static async Task<Arranged> EverythingAsync(WhatsAppAssistantAgentRow? agent = null)
    {
        var arranged = await PendingAsync(agent);
        var context = arranged.Host.Context;
        arranged.Host.Forms.Offerable[context.Subject.Id] =
            [new(Form, "Registro de visita", "Cuando cuenta una visita."), new(Guid.NewGuid(), "Parte diario", "Cuando cierra el día.")];
        context.Sources.Add(new FakePersonalReadSource());
        context.Permissions.Permissions[context.Subject.Id] = ["reports.read"];
        context.Knowledge.Facts.Add(new("hours-1", "Horario", "Lunes a viernes de 9 a 18."));
        return arranged;
    }
}
