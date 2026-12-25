using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352, the owner, 2026-12-25): a message that matches a «No responder» case and also asks for something the assistant can do
/// gets that, as if it had come alone; with only a greeting, a thanks or something it does not know, it stays silent.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private static readonly Guid Quiet = Guid.Parse("018f0000-0000-7000-8000-000000000107");
    private static WhatsAppAssistantReplyPayload QuietCase => new("noReply", "own", Quiet, "Saluda por las fiestas", "Es un saludo de fiestas.", null, null, null, null);

    [Theory]
    [InlineData("question")]
    [InlineData("case")]
    [InlineData("buttons")]
    [InlineData("two")]
    [InlineData("unknownAndCase")]
    [InlineData("form")]
    [InlineData("whichForm")]
    [InlineData("support")]
    [InlineData("person")]
    [InlineData("blockedTopic")]
    [InlineData("personCase")]
    [InlineData("rejected")]
    [InlineData("supportAndPerson")]
    [InlineData("data")]
    public async Task What_comes_with_a_case_that_does_not_reply_is_answered_as_if_it_had_come_alone(string what)
    {
        foreach (var handoff in new[] { true, false })
        {
            var alone = await SentAsync(what, handoff, quiet: null, quietFirst: false);
            Assert.NotEqual("NoReply", alone.State);
            Assert.NotEmpty(alone.Outgoing);

            foreach (var quietFirst in new[] { true, false })
            {
                Assert.Equivalent(alone, await SentAsync(what, handoff, QuietCase, quietFirst), strict: true);
                // What the model leaves without a reply by itself, as a thanks, gives way too.
                Assert.Equivalent(alone, await SentAsync(what, handoff, Silent, quietFirst), strict: true);
            }
        }
    }

    // «¡Felices fiestas! Quiero cargar un formulario», with a case that leaves the greetings of the holidays without a reply.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_form_asked_with_a_greeting_that_gets_no_reply_goes_out(bool withGreeting)
    {
        foreach (var handoff in new[] { true, false })
        {
            foreach (var formFirst in new[] { true, false })
            {
                var arranged = await QuietAsync(handoff);
                (AssistantCapabilityReference, AssistantCapabilityPayload)[] holidays = withGreeting
                    ? [(ReplyV2, QuietCase), (ReplyV2, Fixed("greeting"))] : [(ReplyV2, QuietCase)];

                await CompleteManyAsync(arranged, formFirst ? [(Registration, FormPayload), .. holidays] : [.. holidays, (Registration, FormPayload)]);

                Assert.Equal(WhatsAppOutgoingMessageKind.Flow, Assert.Single(arranged.Host.Conversation.Outgoing).Kind);
                Assert.Equal(WhatsAppConversationMode.Assistant, arranged.Host.Context.Contact.Mode);
            }
        }
    }

    // «Hola, quiero cargar un formulario»: the fixed greeting is only for who only greets, so what came with it goes out as if alone.
    [Theory]
    [InlineData("question")]
    [InlineData("case")]
    [InlineData("form")]
    [InlineData("whichForm")]
    [InlineData("support")]
    [InlineData("person")]
    [InlineData("blockedTopic")]
    [InlineData("data")]
    public async Task What_comes_with_a_fixed_greeting_is_answered_as_if_it_had_come_alone(string what)
    {
        foreach (var handoff in new[] { true, false })
        {
            var alone = await SentAsync(what, handoff, quiet: null, quietFirst: false);
            Assert.NotEmpty(alone.Outgoing);

            foreach (var greetingFirst in new[] { true, false })
                Assert.Equivalent(alone, await SentAsync(what, handoff, Fixed("greeting"), greetingFirst), strict: true);
        }
    }

    // A thanks that the model leaves without a reply gives way to the fixed text that answers something.
    [Theory]
    [InlineData("cannotHelp")]
    [InlineData("greeting")]
    public async Task A_thanks_without_a_reply_gives_way_to_a_fixed_text(string kind)
    {
        foreach (var handoff in new[] { true, false })
        {
            var alone = await SentAsync(kind, handoff, quiet: null, quietFirst: false);
            Assert.StartsWith(kind == "greeting" ? "Text|¡Hola!" : "Text|No sé contestarte sobre eso.", Assert.Single(alone.Outgoing), StringComparison.Ordinal);

            foreach (var thanksFirst in new[] { true, false })
                Assert.Equivalent(alone, await SentAsync(kind, handoff, Silent, thanksFirst), strict: true);
        }
    }

    // The daily limit is the one of what goes out.
    [Theory]
    [InlineData(true, HandoffMessage)]
    [InlineData(false, LimitReached)]
    public async Task What_comes_with_a_case_that_does_not_reply_counts_against_the_day(bool handoff, string expected)
    {
        var arranged = await QuietAsync(handoff);
        arranged.History.Replies = 10;

        await CompleteManyAsync(arranged, (ReplyV2, QuietCase), (ReplyV2, ExactHours));

        Assert.Equal(expected, Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    // The fixed greeting and «no sé» do not break the silence, together or in any order (the drafted ones are for the instructions).
    [Fact]
    public async Task A_case_that_does_not_reply_stays_silent_with_both_fixed_texts()
    {
        foreach (var quietFirst in new[] { true, false })
        {
            var arranged = await QuietAsync(handoff: true);
            (AssistantCapabilityReference, AssistantCapabilityPayload)[] texts = [(ReplyV2, CannotHelp), (ReplyV2, Fixed("greeting"))];

            await CompleteManyAsync(arranged, quietFirst ? [(ReplyV2, QuietCase), .. texts] : [.. texts, (ReplyV2, QuietCase)]);

            AssertSilent(arranged);
        }
    }

    private sealed record Sent(string State, WhatsAppConversationMode Mode, string? HandoffCode, IReadOnlyList<string> Outgoing);

    private static async Task<Sent> SentAsync(string what, bool handoff, WhatsAppAssistantReplyPayload? quiet, bool quietFirst)
    {
        var arranged = await QuietAsync(handoff, data: what == "data");
        var form = arranged.Host.Forms.Prefill.Value.Form;
        arranged.Host.Forms.Clarification = new StructuredFormClarificationResponse("¿Qué formulario querés completar?",
            [new(form.DefinitionId, form.VersionId, "Visita", 4), new(Quiet, Quiet, "Compra", 5)]);
        (AssistantCapabilityReference, AssistantCapabilityPayload)[] asked = what switch
        {
            "question" => [(DraftV2, WithoutCase("Sí, tenemos estacionamiento."))],
            "case" => [(ReplyV2, ExactHours)],
            "buttons" => [(ReplyV2, new WhatsAppAssistantReplyPayload("askButtons", "own", Question, "Quiere registrar una visita", "Quiere registrar.", "¿Registrar?", [], null, null))],
            "two" => [(ReplyV2, ExactHours), (DraftV2, WithoutCase("Sí, tenemos estacionamiento."))],
            "unknownAndCase" => [(ReplyV2, CannotHelp), (ReplyV2, ExactHours)],
            "form" => [(Registration, FormPayload)],
            "whichForm" => [(new("forms.clarify-registration", 1), FormPayload)],
            "support" => [(SupportCapability, SupportPayload)],
            "person" => [(ReplyV2, Requested)],
            "blockedTopic" => [(ReplyV2, BlockedTopic)],
            "personCase" => [(ReplyV2, PersonCase)],
            "rejected" => [(DraftV2, WithoutCase("Escribinos a https://otro.example.com."))],
            "cannotHelp" or "greeting" => [(ReplyV2, Fixed(what))],
            "supportAndPerson" => [(ReplyV2, Requested), (SupportCapability, SupportPayload)],
            _ => [(AssistantReadProposal.Reference, new AssistantReadProposal(Guid.Empty, 7, []))],
        };

        if (quiet is not null) asked = quietFirst ? [(ReplyV2, quiet), .. asked] : [.. asked, (ReplyV2, quiet)];
        await CompleteManyAsync(arranged, asked);

        var contact = arranged.Host.Context.Contact;
        return new(Assert.Single(arranged.Host.Requests.Rows, row => row.ActionOrdinal == 0).State.ToString(), contact.Mode, contact.HandoffReasonCode,
            [.. arranged.Host.Conversation.Outgoing.Select(outgoing => $"{outgoing.Kind}|{outgoing.Body}|{string.Join(',', outgoing.QuickReplies.Select(reply => reply.Title))}")]);
    }

    private static async Task<Arranged> QuietAsync(bool handoff, bool data = false)
    {
        var agent = handoff ? Agent() : Without(WhatsAppAssistantActionKind.Handoff);
        var arranged = await BuildAsync(agent with
        {
            Cases = [new(Quiet, "Saluda por las fiestas", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.NoReply)), .. agent.Cases],
        });
        var context = arranged.Host.Context;
        context.Agents.Agent = arranged.Agents.Agent;
        context.Support.Installed = true;
        context.Support.Requesters.Add(context.Subject.Id);
        if (data)
        {
            context.Sources.Add(new FakePersonalReadSource());
            context.Permissions.Permissions[context.Subject.Id] = ["reports.read"];
            arranged.Host.Assistant.Outcome = arranged.Host.Assistant.Outcome.Value with { PersonalAnswer = new("Hoy hay 42.") };
        }

        context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var work = await arranged.Dispatch.PrepareAsync(context.Contact.Id, Ct);
        return arranged with { RequestId = work.Value!.RequestId };
    }
}
