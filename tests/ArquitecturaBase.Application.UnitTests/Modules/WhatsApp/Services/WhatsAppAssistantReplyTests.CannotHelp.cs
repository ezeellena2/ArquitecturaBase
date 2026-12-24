using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): a message that matches no case gets an answer. The model drafts it with the business information, or says that it
/// does not know; when it cannot draft, the server sends its fixed text with only what this person can use.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private static readonly AssistantCapabilityReference ReplyV2 = new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2);
    private static readonly WhatsAppAssistantReplyPayload CannotHelp = new("cannotHelp", "fallback", null, null, "Pregunta por el clima.", null, null, null, null);

    [Theory]
    [InlineData("Abrimos de lunes a viernes de 9 a 18.", "Horario")]
    [InlineData("No sé contestarte sobre el clima. Te puedo ayudar con los horarios y con el registro de visitas.", null)]
    public async Task Without_a_case_a_drafted_reply_goes_out_with_the_business_information_or_saying_what_it_knows(string text, string? used)
    {
        var arranged = await PendingAsync();

        await CompleteAsync(arranged, WhatsAppAssistantAgentCapabilitySource.DraftId,
            new WhatsAppAssistantDraftPayload("fallback", null, null, text, "No encaja en ningún caso.", used is null ? [] : [used], []),
            Knowledge("Lunes a viernes de 9 a 18."));

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((text, false), (outgoing.Body, outgoing.IsAssistantHandoff));
        var record = WhatsAppAssistantReplyRecordCodec.Parse(outgoing.AssistantReplyJson)!;
        Assert.Equal((WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback, (Guid?)null), (record.Kind, record.CaseSource, record.CaseId));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    [Fact]
    public async Task Without_a_case_a_draft_follows_the_same_checks_and_the_limits_of_now()
    {
        var invented = await PendingAsync();
        await CompleteAsync(invented, WhatsAppAssistantAgentCapabilitySource.DraftId,
            new WhatsAppAssistantDraftPayload("fallback", null, null, "Escribinos a https://otro.example.com.", "Pregunta el sitio.", [], []));
        AssertAskedForDetail(invented);

        var turnedOff = await PendingAsync(Without(WhatsAppAssistantActionKind.DraftedReply));
        await CompleteAsync(turnedOff, WhatsAppAssistantAgentCapabilitySource.DraftId,
            new WhatsAppAssistantDraftPayload("fallback", null, null, "Abrimos de 9 a 18.", "Pregunta el horario.", [], []));
        AssertAskedForDetail(turnedOff);
    }

    [Fact]
    public async Task The_fixed_text_names_everything_this_person_can_use()
    {
        var arranged = await EverythingAsync();

        Assert.True((await CompleteAsync(arranged, ReplyV2, CannotHelp)).IsSuccess);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("No sé contestarte sobre eso. Te puedo ayudar con:\n• Registro de visita\n• Parte diario\n• Consultas de datos\n"
            + "• Información del negocio\n• Hablar con una persona", outgoing.Body);
        Assert.False(outgoing.IsAssistantHandoff);
        var record = WhatsAppAssistantReplyRecordCodec.Parse(outgoing.AssistantReplyJson)!;
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Fallback, (Guid?)null, "Pregunta por el clima."),
            (record.Kind, record.CaseSource, record.CaseId, record.Reason));
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    [Fact]
    public async Task The_fixed_text_goes_in_the_language_of_the_conversation()
    {
        var arranged = await EverythingAsync();
        var context = arranged.Host.Context;
        var proposal = new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), ReplyV2, CannotHelp);

        var text = await context.CannotHelp(arranged.Host.Forms, arranged.Agents).FindTextAsync([proposal], context.Subject.Id, "en", Ct);

        Assert.Equal("I can't answer that. I can help you with:\n• Registro de visita\n• Parte diario\n• Data questions\n"
            + "• Business information\n• Talking to a person", text);
    }

    [Fact]
    public async Task The_fixed_text_leaves_out_what_this_person_cannot_use()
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
    public async Task With_drafting_turned_off_the_fixed_text_offers_only_what_still_works()
    {
        var arranged = await EverythingAsync(Without(WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantActionKind.Handoff));

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        Assert.Equal("No sé contestarte sobre eso. Te puedo ayudar con:\n• Registro de visita\n• Parte diario", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task With_nothing_to_offer_the_fixed_text_has_no_list()
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        Assert.Equal("No sé contestarte sobre eso. Contámelo de otra forma y veo si te puedo ayudar.", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Fact]
    public async Task The_fixed_text_fits_one_message_and_keeps_what_is_not_a_form()
    {
        var arranged = await EverythingAsync();
        arranged.Host.Forms.Offerable[arranged.Host.Context.Subject.Id] =
            [.. Enumerable.Range(1, 100).Select(index => new StructuredAssistantFormRow(Guid.NewGuid(), new string('a', 116) + index, "Cuando lo pide."))];

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        var body = Assert.Single(arranged.Host.Conversation.Outgoing).Body!;
        Assert.InRange(body.Length, 3000, WhatsAppMessage.MaxBodyLength);
        Assert.EndsWith("• Consultas de datos\n• Información del negocio\n• Hablar con una persona", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(9, "ExactText")]
    [InlineData(10, "Handoff")]
    public async Task The_fixed_text_counts_against_the_daily_replies(int today, string kind)
    {
        var arranged = await PendingAsync();
        arranged.History.Replies = today;

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        var record = WhatsAppAssistantReplyRecordCodec.Parse(Assert.Single(arranged.Host.Conversation.Outgoing).AssistantReplyJson)!;
        Assert.Equal((kind, today == 10 ? "dailyReplyLimit" : null), (record.Kind.ToString(), record.HandoffReasonCode));
    }

    // A turn sealed before the deploy closes with whatsapp.reply@1, which never knew «cannotHelp»; the rest answers the same.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Both_versions_of_the_reply_close_a_turn_the_same_way(int version)
    {
        var reply = new AssistantCapabilityReference(WhatsAppAssistantAgentCapabilitySource.ReplyId, version);
        var exact = await PendingAsync();
        await CompleteAsync(exact, reply, new WhatsAppAssistantReplyPayload("exactText", "own", Hours, "Pregunta por el horario", "Pregunta el horario.", "Un texto anterior", null, null, null));
        Assert.Equal("Abrimos de 9 a 18.", Assert.Single(exact.Host.Conversation.Outgoing).Body);

        var silent = await PendingAsync();
        await CompleteAsync(silent, reply, new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Es un saludo de cierre.", null, null, null, null));
        Assert.Empty(silent.Host.Conversation.Outgoing);
        Assert.Equal(WhatsAppAssistantRequestState.NoReply, Assert.Single(silent.Host.Requests.Rows).State);

        var blocked = await PendingAsync();
        await CompleteAsync(blocked, reply, new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Pide un precio.", "Te paso", null, "blockedTopic", null));
        Assert.True(Assert.Single(blocked.Host.Conversation.Outgoing).IsAssistantHandoff);
        Assert.Equal((WhatsAppConversationMode.Manual, "blockedTopic"), (blocked.Host.Context.Contact.Mode, blocked.Host.Context.Contact.HandoffReasonCode));
    }

    [Fact]
    public async Task A_case_that_says_not_to_reply_stays_silent()
    {
        var chain = Guid.NewGuid();
        var agent = Agent();
        var arranged = await PendingAsync(agent with
        {
            Cases = [.. agent.Cases, new(chain, "Reenvía una cadena", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.NoReply))],
        });

        await CompleteAsync(arranged, ReplyV2, new WhatsAppAssistantReplyPayload("noReply", "own", chain, "Reenvía una cadena", "Es una cadena.", null, null, null, null));

        Assert.Empty(arranged.Host.Conversation.Outgoing);
        Assert.Equal(WhatsAppAssistantRequestState.NoReply, Assert.Single(arranged.Host.Requests.Rows).State);
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }

    private static void AssertAskedForDetail(Arranged arranged)
    {
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal(("¿Me contás un poco más sobre qué necesitás saber?", false), (outgoing.Body, outgoing.IsAssistantHandoff));
        var contact = arranged.Host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Assistant, false, (string?)null), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
    }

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
