using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>Casos del asistente (H2 with a text): in Atención manual the suggestion can be a text for the operator's composer.</summary>
public sealed partial class WhatsAppAssistantSuggestionPolicyTests
{
    [Fact]
    public async Task A_case_text_is_a_suggestion_for_the_composer_of_the_operator()
    {
        var (host, reference) = await ReferenceAsync();
        var caseId = Guid.CreateVersion7();
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.reply", 1),
            new WhatsAppAssistantReplyPayload("exactText", "own", caseId, "Pregunta por el horario", "Pregunta el horario.", "Abrimos de 9 a 18.", null, null, null),
            AssistantCapabilityRole.None));

        var result = await WhatsAppAssistantTurnFixture.CreateSuggestions(host, new FakeAssistantForms())
            .ReadAsync(reference, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppAssistantRequestState.Ready, result.Value.Response.State);
        var text = result.Value.Response.TextProposal!;
        Assert.Equal(("Abrimos de 9 a 18.", WhatsAppAssistantCaseSource.Own, "Pregunta por el horario"), (text.Text, text.CaseSource, text.CaseTitle));
        Assert.Null(result.Value.Response.Proposal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_checked_draft_is_suggested_with_what_it_used_and_a_rejected_one_is_not(int version)
    {
        var (host, reference) = await ReferenceAsync();
        var policy = WhatsAppAssistantTurnFixture.CreateSuggestions(host, new FakeAssistantForms());
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.draft-reply", version),
            new WhatsAppAssistantDraftPayload("fallback", null, null, "Abrimos de lunes a viernes de 9 a 18.", "Pregunta el horario.", ["Horario"], []),
            AssistantCapabilityRole.None));

        var draft = await policy.ReadAsync(reference, TestContext.Current.CancellationToken);
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.draft-reply", version),
            new WhatsAppAssistantDraftPayload("fallback", null, null, "Reservá en https://otro.example", "Quiere reservar.", [], ["link"]),
            AssistantCapabilityRole.None));
        var rejected = await policy.ReadAsync(reference, TestContext.Current.CancellationToken);

        Assert.Equal((WhatsAppAssistantCaseSource.Fallback, "Horario"), (draft.Value.Response.TextProposal!.CaseSource, Assert.Single(draft.Value.Response.TextProposal.Used)));
        Assert.Equal(WhatsAppAssistantRequestState.NoReply, rejected.Value.Response.State);
        Assert.Null(rejected.Value.Response.TextProposal);
    }

    // I4 and CO4-B: the second versions suggest the same text the conversation would send, and nothing goes out on its own.
    [Theory]
    [InlineData("cannotHelp", "es", "No sé contestarte sobre eso. Te puedo ayudar con:", "Hablar con una persona")]
    [InlineData("greeting", "es", "¡Hola! Te puedo ayudar con:", "Hablar con una persona")]
    [InlineData("cannotHelp", "en", "I can't answer that. I can help you with:", "Talking to a person")]
    [InlineData("greeting", "en", "Hi! I can help you with:", "Talking to a person")]
    public async Task A_fixed_text_without_a_case_is_suggested_with_what_the_person_can_use(string kind, string culture, string opening, string person)
    {
        var (host, reference) = await ReferenceAsync(culture);
        var policy = WithFixedTexts(host);
        // The person may ask for support in their own conversation, but Atención manual does not offer it, so it is not named.
        host.Context.Support.Installed = true;
        host.Context.Support.Requesters.Add(host.Context.Subject.Id);
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.reply", 2),
            new WhatsAppAssistantReplyPayload(kind, "fallback", null, null, "Motivo.", null, null, null, null), AssistantCapabilityRole.None));

        var result = await policy.ReadAsync(reference, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppAssistantRequestState.Ready, result.Value.Response.State);
        var text = result.Value.Response.TextProposal!;
        Assert.Equal((opening + "\n• Registro de visita\n• " + person, WhatsAppAssistantCaseSource.Fallback, (string?)null),
            (text.Text, text.CaseSource, text.CaseTitle));
        Assert.Empty(host.Conversation.Outgoing);
    }

    [Fact]
    public async Task The_second_versions_suggest_a_case_text_and_a_draft_and_nothing_when_a_person_is_asked_for()
    {
        var (host, reference) = await ReferenceAsync();
        var policy = WithFixedTexts(host);
        async Task<WhatsAppAssistantSuggestionResponse> ReadAsync(string id, AssistantCapabilityPayload payload)
        {
            host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new(id, 2), payload, AssistantCapabilityRole.None));
            return (await policy.ReadAsync(reference, TestContext.Current.CancellationToken)).Value.Response;
        }

        Assert.Equal("Abrimos de 9 a 18.", (await ReadAsync("whatsapp.reply",
            new WhatsAppAssistantReplyPayload("exactText", "own", Guid.CreateVersion7(), "Horario", "Motivo.", "Abrimos de 9 a 18.", null, null, null))).TextProposal?.Text);
        Assert.Equal("No sé contestarte sobre el clima.", (await ReadAsync("whatsapp.draft-reply",
            new WhatsAppAssistantDraftPayload("fallback", null, null, "No sé contestarte sobre el clima.", "Motivo.", [], []))).TextProposal?.Text);
        var person = await ReadAsync("whatsapp.reply", new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Motivo.", null, null, "requested", null));
        Assert.Equal((WhatsAppAssistantRequestState.NoReply, null), (person.State, person.TextProposal));
    }

    // Task 2: the operator is already the person, so there is nothing to suggest, and reading it neither sends nor moves the conversation.
    [Theory]
    [InlineData("es", true)]
    [InlineData("es", false)]
    [InlineData("en", true)]
    [InlineData("en", false)]
    public async Task Asking_for_a_person_suggests_nothing_and_leaves_the_conversation_as_it_was(string culture, bool allowed)
    {
        var (host, reference) = await ReferenceAsync(culture);
        var policy = WithFixedTexts(host);
        var agent = host.Context.Agents.Agent!;
        if (!allowed) host.Context.Agents.Agent = agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } };
        var mode = host.Context.Contact.Mode;
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.reply", 2),
            new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Motivo.", null, null, "requested", null), AssistantCapabilityRole.None));

        var result = await policy.ReadAsync(reference, TestContext.Current.CancellationToken);

        Assert.Equal((WhatsAppAssistantRequestState.NoReply, null), (result.Value.Response.State, result.Value.Response.TextProposal));
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Equal((mode, false), (host.Context.Contact.Mode, host.Context.Contact.NeedsPerson));
    }

    private static WhatsAppAssistantSuggestionPolicy WithFixedTexts(WhatsAppAssistantSuggestionFixture host)
    {
        host.Context.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [], WhatsAppAssistantAgentLimits.DefaultLimits);
        host.Forms.Offerable[host.Context.Subject.Id] = [new(Guid.NewGuid(), "Registro de visita", "Cuando cuenta una visita.")];
        return WhatsAppAssistantTurnFixture.CreateSuggestions(host, host.Forms);
    }

    [Fact]
    public async Task A_handoff_leaves_nothing_to_suggest_in_atencion_manual()
    {
        var (host, reference) = await ReferenceAsync();
        host.Assistant.Outcome = Completed(reference.RequestId, new(Guid.NewGuid(), Guid.NewGuid(), new("whatsapp.reply", 1),
            new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Pide una persona.", "Te paso", null, "unknown", null),
            AssistantCapabilityRole.None));

        var result = await WhatsAppAssistantTurnFixture.CreateSuggestions(host, new FakeAssistantForms())
            .ReadAsync(reference, TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppAssistantRequestState.NoReply, result.Value.Response.State);
        Assert.Null(result.Value.Response.TextProposal);
    }
}
