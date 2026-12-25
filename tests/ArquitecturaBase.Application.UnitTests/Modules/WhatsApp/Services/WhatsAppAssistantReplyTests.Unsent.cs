using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): what answers when the assistant's reply cannot go out. It asks for more detail and stays with the assistant, except
/// for what already asked for a person: the person, a blocked topic or a case of the business that hands off.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private const string MoreDetail = "¿Me contás un poco más sobre qué necesitás saber?";
    private const string LimitReached = "Se alcanzó el límite de hoy. Podés volver a intentar mañana en este chat.";
    private const string HandoffMessage = "Te paso con una persona del equipo.";
    private static readonly AssistantCapabilityReference Registration = new("forms.propose-registration", 1);
    private static readonly WhatsAppAssistantNoReplyPayload FormPayload = new("not_form");
    private static WhatsAppAssistantReplyPayload BlockedTopic => new("handoff", "fallback", null, null, "Es un tema bloqueado.", "Te paso", null, "blockedTopic", null);
    private static WhatsAppAssistantReplyPayload PersonCase => new("handoff", "own", Person, "Pide hablar con una persona", "Encaja su caso.", "Te paso", null, "case", null);
    private static WhatsAppAssistantReplyPayload PausedCase => new("exactText", "own", Paused, "Caso en pausa", "Lo pidió.", "No sale.", null, null, null);
    private static WhatsAppAssistantReplyPayload Silent => new("noReply", "fallback", null, null, "Sólo agradece.", null, null, null, null);

    // Criterion 7: a reply that does not pass asks for more detail, with Derivar on or off, and the conversation stays with the assistant.
    [Theory]
    [InlineData("link", true)]
    [InlineData("link", false)]
    [InlineData("tooLong", true)]
    [InlineData("paused", true)]
    [InlineData("form", true)]
    [InlineData("form", false)]
    public async Task What_does_not_pass_asks_for_more_detail_and_stays_with_the_assistant(string what, bool handoff)
    {
        var arranged = await PendingAsync(handoff ? null : Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteManyAsync(arranged, what switch
        {
            "link" => [(DraftV2, WithoutCase("Escribinos a https://otro.example.com."))],
            "tooLong" => [(DraftV2, WithoutCase(string.Join(' ', Enumerable.Repeat("Abrimos de lunes a viernes.", 40))))],
            "paused" => [(ReplyV2, PausedCase)],
            _ => [(ReplyV2, ExactHours), (Registration, FormPayload)],
        });

        AssertStays(arranged, MoreDetail);
    }

    // Criterion 7: what asks for more detail is a message like any other, so it counts against the day, also with a form mixed in.
    [Theory]
    [InlineData(false, 9, true, false, MoreDetail)]
    [InlineData(true, 9, true, false, MoreDetail)]
    [InlineData(false, 10, true, true, HandoffMessage)]
    [InlineData(true, 10, true, true, HandoffMessage)]
    [InlineData(false, 10, false, false, LimitReached)]
    [InlineData(true, 10, false, false, LimitReached)]
    public async Task Asking_for_more_detail_counts_against_the_daily_replies(bool form, int today, bool handoff, bool handsOff, string expected)
    {
        var arranged = await PendingAsync(handoff ? null : Without(WhatsAppAssistantActionKind.Handoff));
        arranged.History.Replies = today;

        await CompleteManyAsync(arranged, form ? [(ReplyV2, ExactHours), (Registration, FormPayload)] : [(ReplyV2, PausedCase)]);

        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((expected, handsOff), (outgoing.Body, outgoing.IsAssistantHandoff));
        Assert.Equal(handsOff ? "dailyReplyLimit" : null, arranged.Host.Context.Contact.HandoffReasonCode);
    }

    // Criterion 9: asking for a person holds whatever else of the reply does not pass.
    [Theory]
    [InlineData("paused")]
    [InlineData("link")]
    [InlineData("form")]
    [InlineData("exact")]
    [InlineData("support")]
    public async Task A_person_asked_with_what_does_not_pass_still_gets_one(string other)
    {
        foreach (var personFirst in new[] { true, false })
        {
            var arranged = await PendingAsync();

            await CompleteManyAsync(arranged, WithPerson(other, personFirst));

            var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
            Assert.Equal((HandoffMessage, true), (outgoing.Body, outgoing.IsAssistantHandoff));
            Assert.Equal((WhatsAppConversationMode.Manual, "requested"), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.HandoffReasonCode));
        }
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("link")]
    [InlineData("form")]
    [InlineData("support")]
    public async Task With_handoff_turned_off_a_person_asked_with_what_does_not_pass_is_told_that_it_cannot(string other)
    {
        foreach (var personFirst in new[] { true, false })
        {
            var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

            await CompleteManyAsync(arranged, WithPerson(other, personFirst));

            AssertStays(arranged, NoHandoffNotice);
        }
    }

    // Criterion 11: with Derivar off both things are answered, in the order they were asked.
    [Fact]
    public async Task With_handoff_turned_off_the_hours_and_a_person_asked_in_one_message_are_both_answered()
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));

        await CompleteManyAsync(arranged, [(DraftV2, WithoutCase("Abrimos de lunes a viernes de 9 a 18.")), (ReplyV2, Requested)]);

        Assert.Equal(["Abrimos de lunes a viernes de 9 a 18.", NoHandoffNotice], arranged.Host.Conversation.Outgoing.Select(message => message.Body));
        Assert.All(arranged.Host.Conversation.Outgoing, message => Assert.False(message.IsAssistantHandoff));
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.NeedsPerson));
    }

    // A question with a blocked topic, or with a case that hands off, keeps handing off: the business configured it that way.
    [Theory]
    [InlineData("blockedTopic", 1)]
    [InlineData("blockedTopic", 2)]
    [InlineData("case", 1)]
    [InlineData("case", 2)]
    public async Task A_question_with_what_the_business_hands_off_still_hands_off(string code, int version)
    {
        foreach (var form in new[] { false, true })
            foreach (var questionFirst in new[] { true, false })
            {
                var arranged = await PendingAsync();
                (AssistantCapabilityReference, AssistantCapabilityPayload) handoff = (ReplyV2 with { Version = version }, code == "case" ? PersonCase : BlockedTopic),
                    question = form ? (Registration, FormPayload) : (ReplyV2 with { Version = version }, ExactHours);

                await CompleteManyAsync(arranged, questionFirst ? [question, handoff] : [handoff, question]);

                var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
                Assert.Equal((HandoffMessage, true), (outgoing.Body, outgoing.IsAssistantHandoff));
                Assert.Equal((WhatsAppConversationMode.Manual, code), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.HandoffReasonCode));
            }
    }

    // Criterion 1: a data question that cannot be delivered hands off, as before; with Derivar off it asks for more detail, as before.
    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "El artículo 10 es SOJA GRANEL.", false)]
    [InlineData(false, null, true)]
    public async Task A_data_question_that_cannot_be_delivered_hands_off(bool handoff, string? answer, bool drafts)
    {
        var arranged = await BuildAsync();
        var context = arranged.Host.Context;
        arranged.Agents.Agent = context.Agents.Agent = (handoff, drafts) switch
        {
            (false, _) => Without(WhatsAppAssistantActionKind.Handoff),
            (_, false) => Without(WhatsAppAssistantActionKind.DraftedReply),
            _ => Agent(),
        };
        context.Sources.Add(new FakePersonalReadSource());
        context.Permissions.Permissions[context.Subject.Id] = ["reports.read"];
        context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var work = await arranged.Dispatch.PrepareAsync(context.Contact.Id, Ct);
        Assert.Contains(AssistantReadProposal.Reference, work.Value!.Operation!.Context.AllowedCapabilities);
        arranged.Host.Assistant.Outcome = arranged.Host.Assistant.Outcome.Value with { PersonalAnswer = answer is null ? null : new(answer) };

        await CompleteAsync(arranged with { RequestId = work.Value.RequestId }, AssistantReadProposal.Reference, new AssistantReadProposal(Guid.NewGuid(), 7, []));

        if (!handoff) AssertStays(arranged, MoreDetail);
        else Assert.Equal((true, "replyNotAllowed"), (Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff, context.Contact.HandoffReasonCode));
    }

    // Criterion 10: a fixed text in the place of a case keeps the case, so the chat does not say that none matched.
    [Theory]
    [InlineData("own", WhatsAppAssistantCaseSource.Own)]
    [InlineData("ownAndForm", WhatsAppAssistantCaseSource.Own)]
    [InlineData("form", WhatsAppAssistantCaseSource.Form)]
    [InlineData("none", WhatsAppAssistantCaseSource.Fallback)]
    [InlineData("ownLimit", WhatsAppAssistantCaseSource.Own)]
    public async Task A_fixed_text_in_the_place_of_a_case_keeps_the_case(string what, WhatsAppAssistantCaseSource expected)
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));
        if (what == "ownLimit") arranged.History.Replies = 10;
        (AssistantCapabilityReference, AssistantCapabilityPayload) rejected = (DraftV2, WithoutCase("Escribinos a https://otro.example.com."));

        await CompleteManyAsync(arranged, what switch
        {
            "own" => [rejected, (ReplyV2, ExactHours)],
            "ownAndForm" => [(Registration, FormPayload), (ReplyV2, ExactHours)],
            "form" => [rejected, (Registration, FormPayload)],
            "none" => [rejected],
            _ => [(ReplyV2, ExactHours)],
        });

        var record = Record(Assert.Single(arranged.Host.Conversation.Outgoing));
        var own = expected == WhatsAppAssistantCaseSource.Own;
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, expected, own ? Hours : (Guid?)null, own ? "Pregunta por el horario" : null),
            (record.Kind, record.CaseSource, record.CaseId, record.CaseTitle));
    }

    // Criterion 10: a tap on a button that changed, with Derivar off: the question was of a case.
    [Fact]
    public async Task A_fixed_text_after_a_tap_keeps_the_case_of_the_question()
    {
        var arranged = await QuestionSentAsync();
        arranged.Agents.Agent = Without(WhatsAppAssistantActionKind.Handoff);
        var tap = Tap(arranged, 2);

        await arranged.Dispatch.PrepareAsync(arranged.Host.Context.Contact.Id, Ct);

        var reply = arranged.Host.Requests.Rows.Single(row => row.SourceMessageId == tap.Id);
        var record = Record(arranged.Host.Conversation.Outgoing.Single(row => row.Id == reply.OutgoingId));
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Own, (Guid?)Question, "Quiere registrar una visita"),
            (record.Kind, record.CaseSource, record.CaseId, record.CaseTitle));
    }

    // Criterion 6: only a thanks. The draft goes out as it is; what the model marks to leave without a reply stays silent, also twice.
    [Fact]
    public async Task A_thanks_without_a_case_gets_the_draft_or_nothing()
    {
        var drafted = await PendingAsync();
        await CompleteAsync(drafted, DraftV2, WithoutCase("¡De nada!"));
        AssertStays(drafted, "¡De nada!");

        foreach (var times in new[] { 1, 2 })
        {
            var silent = await PendingAsync();
            await CompleteManyAsync(silent, [.. Enumerable.Repeat<(AssistantCapabilityReference, AssistantCapabilityPayload)>((ReplyV2, Silent), times)]);
            AssertSilent(silent);
        }
    }

    // Criterion 8: a «No responder» case stays silent, also when the model repeats it or adds a fixed text of a message without a case.
    [Theory]
    [InlineData("alone")]
    [InlineData("twice")]
    [InlineData("cannotHelp")]
    [InlineData("greeting")]
    [InlineData("thanks")]
    public async Task A_case_that_does_not_reply_stays_silent(string with)
    {
        var quiet = Guid.CreateVersion7();
        var agent = Agent();
        var payload = new WhatsAppAssistantReplyPayload("noReply", "own", quiet, "Manda publicidad", "Es publicidad.", null, null, null, null);
        var arranged = await PendingAsync(agent with
        {
            Cases = [.. agent.Cases, new(quiet, "Manda publicidad", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.NoReply))],
        });

        await CompleteManyAsync(arranged, with switch
        {
            "alone" => [(ReplyV2, payload)],
            "twice" => [(ReplyV2, payload), (ReplyV2, payload)],
            "thanks" => [(ReplyV2, Silent), (ReplyV2, payload)],
            _ => [(ReplyV2, Fixed(with)), (ReplyV2, payload)],
        });

        AssertSilent(arranged);
        var record = WhatsAppAssistantReplyRecordCodec.Parse(Assert.Single(arranged.Host.Requests.Rows).OutcomeJson)!;
        Assert.Equal((WhatsAppAssistantCaseSource.Own, "Manda publicidad"), (record.CaseSource, record.CaseTitle));
    }

    private static (AssistantCapabilityReference, AssistantCapabilityPayload)[] WithPerson(string other, bool personFirst)
    {
        (AssistantCapabilityReference, AssistantCapabilityPayload) person = (ReplyV2, Requested), second = other switch
        {
            "paused" => (ReplyV2, PausedCase),
            "link" => (DraftV2, WithoutCase("Escribinos a https://otro.example.com.")),
            "form" => (Registration, FormPayload),
            "support" => (new("support.propose-request", 1), new SupportRequestProposalPayload("problem", "No abre", "La app no abre.", null)),
            _ => (ReplyV2, ExactHours),
        };
        return personFirst ? [person, second] : [second, person];
    }

    private static WhatsAppAssistantDraftPayload WithoutCase(string text) => new("fallback", null, null, text, "No encaja en ningún caso.", [], []);

    private static void AssertStays(Arranged arranged, string text)
    {
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal((text, false), (outgoing.Body, outgoing.IsAssistantHandoff));
        var contact = arranged.Host.Context.Contact;
        Assert.Equal((WhatsAppConversationMode.Assistant, false, (string?)null), (contact.Mode, contact.NeedsPerson, contact.HandoffReasonCode));
    }

    private static void AssertSilent(Arranged arranged)
    {
        Assert.Empty(arranged.Host.Conversation.Outgoing);
        Assert.Equal(WhatsAppAssistantRequestState.NoReply, Assert.Single(arranged.Host.Requests.Rows).State);
        Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
    }
}
