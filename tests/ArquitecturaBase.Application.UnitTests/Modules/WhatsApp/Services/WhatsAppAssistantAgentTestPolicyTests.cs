using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// Probar (AS3) works like a conversation with the agent: the same preloads, up to three proposals and the same checks.
public sealed class WhatsAppAssistantAgentTestPolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid Hours = Guid.Parse("018f0000-0000-7000-8000-000000000201");

    private static WhatsAppAssistantAgentRow Agent() => new(1, "es",
        new("Asistente", "Soy el asistente del negocio.", "Cercano.", "Responde consultas.", "No da precios.", new("Te paso con una persona del equipo.", null)),
        [new(Hours, "Pregunta por el horario", WhatsAppAssistantInputType.Any, true,
            new(WhatsAppAssistantActionKind.ExactText, Text: new("Abrimos de 9 a 18.", null)))],
        WhatsAppAssistantAgentLimits.DefaultLimits);

    private static AssistantOperationResponse Operation(params (string Capability, AssistantCapabilityPayload Payload)[] selected)
    {
        var turn = Guid.NewGuid();
        AssistantObservedProposal[] proposals = [.. selected.Select(item => new AssistantObservedProposal(turn, Guid.NewGuid(), new(item.Capability, 1), item.Payload,
            FakeInstalledAssistantCapabilities.RoleOf(new(item.Capability, 1))))];
        return new(Guid.NewGuid(), "completed", proposals[0], null, null) { Proposals = proposals };
    }

    private static readonly WhatsAppAssistantReplyPayload ExactHours = new("exactText", "own", Hours, "Pregunta por el horario", "Pregunta el horario.",
        "Un texto anterior", null, null, null);

    [Fact]
    public async Task A_test_preloads_the_agent_like_a_conversation_and_closes_on_up_to_three_proposals()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp());
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
        Assert.Equal(new AssistantCapabilityReference[] { new(WhatsAppAssistantAgentCapabilitySource.AgentId, 2), new("forms.assistant-candidates", 1),
            new(WhatsAppAssistantAgentCapabilitySource.HistoryId, 1) }, context.PreloadedCapabilities);
        Assert.DoesNotContain(context.AllowedCapabilities, capability => context.PreloadedCapabilities!.Contains(capability));
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", 2) }, context.AllowedTerminals);
    }

    [Fact]
    public async Task Several_actions_are_shown_in_order_and_a_form_mixed_with_them_shows_that_it_asks_for_more_detail()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp());
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        var replies = await policy.ActionsAsync(Operation((WhatsAppAssistantAgentCapabilitySource.ReplyId, ExactHours),
            (WhatsAppAssistantAgentCapabilitySource.ReplyId, ExactHours)), Agent(), context, Ct);
        Assert.Equal(new[] { WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantActionKind.ExactText }, replies.Select(action => action.Kind));

        var mixed = await policy.ActionsAsync(Operation((WhatsAppAssistantAgentCapabilitySource.ReplyId, ExactHours),
            ("forms.propose-registration", new WhatsAppAssistantNoReplyPayload("not_form"))), Agent(), context, Ct);
        // Criterion 10: the case matched, so the test does not say that none did.
        var detail = Assert.Single(mixed);
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Own, "Pregunta por el horario", "¿Me contás un poco más sobre qué necesitás saber?"),
            (detail.Kind, detail.CaseSource, detail.CaseTitle, detail.Text));
    }

    // AB-352: what a conversation would answer when the reply does not pass, also in a test.
    [Theory]
    [InlineData("requested", true, "Te paso con una persona del equipo.")]
    [InlineData("requested", false, "Desde acá no puedo pasarte con una persona. Contame qué necesitás y veo si te puedo ayudar.")]
    [InlineData("blockedTopic", true, "Te paso con una persona del equipo.")]
    public async Task A_test_shows_the_person_or_the_topic_that_hands_off_when_it_comes_with_a_form(string code, bool allowed, string text)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp());
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
        var agent = Agent();
        if (!allowed) agent = agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } };
        AssistantObservedProposal[] proposals =
        [
            new(Guid.NewGuid(), Guid.NewGuid(), new("forms.propose-registration", 1), new WhatsAppAssistantNoReplyPayload("not_form"),
                AssistantCapabilityRole.Registration),
            new(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2),
                new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Motivo.", null, null, code, null), AssistantCapabilityRole.None),
        ];

        var action = Assert.Single(await policy.ActionsAsync(new(Guid.NewGuid(), "completed", proposals[0], null, null) { Proposals = proposals }, agent, context, Ct));

        Assert.Equal((allowed ? WhatsAppAssistantActionKind.Handoff : WhatsAppAssistantActionKind.ExactText, allowed ? code : null, text),
            (action.Kind, action.HandoffReasonCode, action.Text));
    }

    // I4 and CO4-B: Probar shows whole what the proposals would send, for the chosen account and not for who tests.
    [Fact]
    public async Task A_test_with_a_sealed_reply_or_draft_shows_what_the_conversation_would_send()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Agents.Agent = Agent();
        var forms = new FakeAssistantForms();
        forms.Offerable[fixture.Subject.Id] = [new(Guid.NewGuid(), "Registro de visita", "Cuando cuenta una visita.")];
        forms.Offerable[fixture.Operator.Id] = [new(Guid.NewGuid(), "Sólo de quien prueba", "Nunca.")];
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, forms, new WhatsAppAssistantPresentationFixture.RecordSource(),
            fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp(forms));
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
        async Task<(WhatsAppAssistantActionKind, WhatsAppAssistantCaseSource, string?)> ShownAsync(string id, AssistantCapabilityPayload payload, int version = 2)
        {
            AssistantObservedProposal proposal = new(Guid.NewGuid(), Guid.NewGuid(), new(id, version), payload, AssistantCapabilityRole.None);
            var action = Assert.Single(await policy.ActionsAsync(new(Guid.NewGuid(), "completed", proposal, null, null) { Proposals = [proposal] }, Agent(), context, Ct));
            return (action.Kind, action.CaseSource, action.Text);
        }

        const string List = " Te puedo ayudar con:\n• Registro de visita\n• Hablar con una persona";
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Fallback, "No sé contestarte sobre eso." + List),
            await ShownAsync(WhatsAppAssistantAgentCapabilitySource.ReplyId, new WhatsAppAssistantReplyPayload("cannotHelp", "fallback", null, null, "Motivo.", null, null, null, null)));
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Fallback, "¡Hola!" + List),
            await ShownAsync(WhatsAppAssistantAgentCapabilitySource.ReplyId, new WhatsAppAssistantReplyPayload("greeting", "fallback", null, null, "Motivo.", null, null, null, null)));
        Assert.Equal((WhatsAppAssistantActionKind.Handoff, WhatsAppAssistantCaseSource.Fallback, "Te paso con una persona del equipo."),
            await ShownAsync(WhatsAppAssistantAgentCapabilitySource.ReplyId, new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Motivo.", null, null, "requested", null)));
        Assert.Equal((WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback, "No sé contestarte sobre el clima."),
            await ShownAsync(WhatsAppAssistantAgentCapabilitySource.DraftId, new WhatsAppAssistantDraftPayload("fallback", null, null, "No sé contestarte sobre el clima.", "Motivo.", [], [])));
        const string unconfirmed = "No tengo confirmado el horario.";
        Assert.Equal((WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback, unconfirmed),
            await ShownAsync(WhatsAppAssistantAgentCapabilitySource.DraftId, new WhatsAppAssistantDraftPayload("fallback", null, null, unconfirmed, "Motivo.", [], []), 3));
    }

    // Task 2: Probar shows the same three answers in the language of the chosen account.
    [Theory]
    [InlineData("cannotHelp", true, "es", "No sé contestarte sobre eso. Te puedo ayudar con:\n• Hablar con una persona")]
    [InlineData("cannotHelp", true, "en", "I can't answer that. I can help you with:\n• Talking to a person")]
    [InlineData("handoff", true, "es", "Te paso con una persona del equipo.")]
    [InlineData("handoff", true, "en", "I'll pass you to a person.")]
    [InlineData("handoff", false, "es", "Desde acá no puedo pasarte con una persona. Contame qué necesitás y veo si te puedo ayudar.")]
    [InlineData("handoff", false, "en", "I can't pass you to a person from here. Tell me what you need and I'll see if I can help.")]
    public async Task A_test_hands_off_only_when_a_person_is_asked_for_and_the_limits_allow_it(string kind, bool allowed, string culture, string text)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        await fixture.Users.UpdateProfileAsync(fixture.Subject.Id, "Fictitious subject", culture, "America/Argentina/Buenos_Aires", Ct);
        var agent = allowed ? Agent() : WithoutHandoff();
        agent = agent with { Profile = agent.Profile with { HandoffMessage = new("Te paso con una persona del equipo.", "I'll pass you to a person.") } };
        fixture.Agents.Agent = agent;
        var policy = SupportPolicy(fixture);
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        var action = Assert.Single(await policy.ActionsAsync(Completed(Reply(new(kind, "fallback", null, null, "Motivo.", null, null,
            kind == "handoff" ? "requested" : null, null))), agent, context, Ct));

        Assert.Equal((kind == "handoff" && allowed ? WhatsAppAssistantActionKind.Handoff : WhatsAppAssistantActionKind.ExactText, text), (action.Kind, action.Text));
    }

    // AB-352: the support request is named for the chosen account, only when the test offers its function.
    [Theory]
    [InlineData("cannotHelp", true)]
    [InlineData("cannotHelp", false)]
    [InlineData("greeting", true)]
    [InlineData("greeting", false)]
    public async Task A_test_names_the_support_request_only_for_an_account_that_can_make_it(string kind, bool can)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Agents.Agent = Agent();
        fixture.Support.Installed = true;
        // Who tests can always make one: it is the chosen account that counts.
        fixture.Support.Requesters.UnionWith(can ? [fixture.Operator.Id, fixture.Subject.Id] : [fixture.Operator.Id]);
        var policy = SupportPolicy(fixture);
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
        Assert.Equal(can, context.AllowedCapabilities.Contains(FakeSupportRequestChannel.Capability));

        var action = Assert.Single(await policy.ActionsAsync(Completed(new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2),
            new WhatsAppAssistantReplyPayload(kind, "fallback", null, null, "Motivo.", null, null, null, null), AssistantCapabilityRole.None)), Agent(), context, Ct));

        Assert.Equal((kind == "greeting" ? "¡Hola!" : "No sé contestarte sobre eso.") + " Te puedo ayudar con:"
            + (can ? "\n• Contar un problema con la app o pedir una mejora" : "") + "\n• Hablar con una persona", action.Text);
    }

    // AB-352: with Derivar off a support request with something else goes out, as in a conversation.
    [Theory]
    [InlineData(true, WhatsAppAssistantActionKind.SupportRequest)]
    [InlineData(false, WhatsAppAssistantActionKind.Handoff)]
    public async Task A_test_shows_what_a_support_request_with_a_person_asked_sends(bool off, WhatsAppAssistantActionKind expected)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Support.Installed = true;
        fixture.Support.Requesters.Add(fixture.Subject.Id);
        var agent = off ? WithoutHandoff() : Agent();
        fixture.Agents.Agent = agent;
        var policy = SupportPolicy(fixture);
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        var action = Assert.Single(await policy.ActionsAsync(Completed(new(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2),
            new WhatsAppAssistantReplyPayload("handoff", "fallback", null, null, "Motivo.", null, null, "requested", null), AssistantCapabilityRole.None), Support()), agent, context, Ct));

        Assert.Equal(expected, action.Kind);
    }

    // Criterion 10: the support case matched, so a test that asks for more detail in its place does not say that none did.
    [Fact]
    public async Task A_test_that_asks_for_more_detail_in_the_place_of_a_support_request_keeps_its_case()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Support.Installed = true;
        fixture.Support.Requesters.Add(fixture.Subject.Id);
        var agent = WithoutHandoff() with { SupportCaseActive = false };
        var policy = SupportPolicy(fixture);
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        var action = Assert.Single(await policy.ActionsAsync(Completed(Support()), agent, context, Ct));

        Assert.Equal((WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Own, "Cuenta un problema con la app o pide una mejora.",
            "¿Me contás un poco más sobre qué necesitás saber?"), (action.Kind, action.CaseSource, action.CaseTitle, action.Text));
    }

    // AB-352 (the owner, 2026-12-25): what comes with a «No responder» shows as if it had come alone; with only the fixed texts, the silence.
    [Theory]
    [InlineData("question")]
    [InlineData("case")]
    [InlineData("form")]
    [InlineData("support")]
    [InlineData("person")]
    [InlineData("cannotHelp")]
    [InlineData("greeting")]
    public async Task A_test_shows_what_comes_with_a_case_that_does_not_reply_as_if_it_had_come_alone(string what)
    {
        var form = (await WhatsAppAssistantSuggestionFixture.ReadyAsync()).Forms;
        foreach (var handoff in new[] { true, false })
        {
            var fixture = new WhatsAppAssistantContextFixture();
            fixture.Support.Installed = true;
            fixture.Support.Requesters.Add(fixture.Subject.Id);
            var agent = Agent();
            if (!handoff) agent = agent with { Limits = agent.Limits with { AllowedActions = [.. agent.Limits.AllowedActions.Where(action => action != WhatsAppAssistantActionKind.Handoff)] } };
            var quietId = Guid.NewGuid();
            agent = agent with { Cases = [new(quietId, "Saluda", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.NoReply)), .. agent.Cases] };
            fixture.Agents.Agent = agent;
            var policy = SupportPolicy(fixture, form);
            var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
            var quiet = Reply(new("noReply", "own", quietId, "Saluda", "Es un saludo.", null, null, null, null));
            var asked = what switch
            {
                "question" => new(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAssistantAgentCapabilitySource.DraftId, 2),
                    new WhatsAppAssistantDraftPayload("fallback", null, null, "Sí, tenemos estacionamiento.", "No encaja en ningún caso.", [], []),
                    AssistantCapabilityRole.None),
                "case" => Reply(ExactHours),
                "form" => new(Guid.NewGuid(), Guid.NewGuid(), new("forms.propose-registration", 1), new WhatsAppAssistantNoReplyPayload("not_form"),
                    AssistantCapabilityRole.Registration),
                "support" => Support(),
                "person" => Reply(new("handoff", "fallback", null, null, "Motivo.", null, null, "requested", null)),
                _ => Reply(new(what, "fallback", null, null, "Motivo.", null, null, null, null)),
            };

            var alone = await policy.ActionsAsync(Completed(asked), agent, context, Ct);
            Assert.NotEmpty(alone);
            foreach (var together in new[] { Completed(quiet, asked), Completed(asked, quiet) })
            {
                var shown = await policy.ActionsAsync(together, agent, context, Ct);
                if (what is "cannotHelp" or "greeting") Assert.Equal((WhatsAppAssistantActionKind.NoReply, "Saluda"), (Assert.Single(shown).Kind, shown[0].CaseTitle));
                else Assert.Equivalent(alone, shown, strict: true);
            }

            // The fixed greeting gives way too, and a thanks without a reply gives way also to the fixed texts.
            var greeting = Reply(new("greeting", "fallback", null, null, "Motivo.", null, null, null, null));
            var thanks = Reply(new("noReply", "fallback", null, null, "Agradece.", null, null, null, null));
            foreach (var together in new[] { Completed(greeting, asked), Completed(asked, greeting), Completed(thanks, asked), Completed(asked, thanks) })
                Assert.Equivalent(alone, await policy.ActionsAsync(together, agent, context, Ct), strict: true);
        }
    }

    private static AssistantObservedProposal Reply(WhatsAppAssistantReplyPayload payload) =>
        new(Guid.NewGuid(), Guid.NewGuid(), new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2), payload, AssistantCapabilityRole.None);

    private static WhatsAppAssistantAgentTestPolicy SupportPolicy(WhatsAppAssistantContextFixture fixture, FakeAssistantForms? forms = null) => new(fixture.Recipients, fixture.Settings,
        forms ?? new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, fixture.Support, fixture.CannotHelp());

    private static AssistantObservedProposal Support() => new(Guid.NewGuid(), Guid.NewGuid(), FakeSupportRequestChannel.Capability,
        new SupportRequestProposalPayload("problem", "No abre", "La app no abre.", null), AssistantCapabilityRole.SupportRequest);

    private static AssistantOperationResponse Completed(params AssistantObservedProposal[] proposals) =>
        new(Guid.NewGuid(), "completed", proposals[0], null, null) { Proposals = proposals };

    private static WhatsAppAssistantAgentRow WithoutHandoff()
    {
        var agent = Agent();
        return agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } };
    }

    // H4: the model reads the real chat, so the engine only runs a test for someone who reads WhatsApp chats.
    [Fact]
    public async Task A_test_reads_the_real_chat_only_for_someone_who_reads_whatsapp_chats()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp());

        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        Assert.Equal(new[] { WhatsAppPermissions.ConfigureAssistant, WhatsAppPermissions.Read }, context.RequiredPermissions.Actor);
        Assert.Empty(context.RequiredPermissions.Subject);
    }

    // H4: why the model chose (it may quote a notice with the values of a response) and what a form would fill are values of records.
    [Fact]
    public void Without_reading_records_a_test_shows_neither_why_nor_what_a_form_would_fill()
    {
        WhatsAppAssistantAgentTestAction[] actions =
        [
            new(WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Own, "Pregunta por el horario", "Leyó el aviso con el total 1.234,5.",
                ["Horario"], "Abrimos de 9 a 18.", null, null, null, null),
            new(WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback, null, "Repite el aviso.", [], "El total fue 1.234,5.",
                null, null, null, null),
            new(WhatsAppAssistantActionKind.SendForm, WhatsAppAssistantCaseSource.Form, "Visita", "Prellenó con el aviso.", [], null, null,
                new("Visita", [new WhatsAppAssistantAgentTestField("Total", "1.234,5")]), null, null),
        ];

        var hidden = WhatsAppAssistantAgentTestPolicy.WithoutRecordValues(actions);

        Assert.All(hidden, action => Assert.Equal("", action.Reason));
        Assert.Equal(("Pregunta por el horario", "Abrimos de 9 a 18.", "Horario"), (hidden[0].CaseTitle, hidden[0].Text, Assert.Single(hidden[0].Used)));
        Assert.Null(hidden[1].Text);
        Assert.Equal("Visita", hidden[2].Form!.Name);
        Assert.Empty(hidden[2].Form!.Fields);
    }

    [Theory]
    [InlineData(true, "Pregunta el horario.")]
    [InlineData(false, "")]
    public async Task The_why_of_an_action_goes_only_to_a_tester_who_reads_records(bool readsRecords, string reason)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        var records = new ActorRecords(readsRecords ? fixture.Operator.Id : Guid.CreateVersion7());
        var policy = new WhatsAppAssistantAgentTestPolicy(fixture.Recipients, fixture.Settings, new FakeAssistantForms(), records, fixture.Capabilities, new UnavailableSupportRequestChannel(), fixture.CannotHelp());
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;

        var action = Assert.Single(await policy.ActionsAsync(Operation((WhatsAppAssistantAgentCapabilitySource.ReplyId, ExactHours)), Agent(), context, Ct));

        Assert.Equal((WhatsAppAssistantActionKind.ExactText, "Abrimos de 9 a 18.", reason), (action.Kind, action.Text, action.Reason));
        Assert.Equal(1, records.Reads);
    }

    // Reads records only for one account, so a test that asked for the Subject's permissions instead of the tester's would fail.
    private sealed class ActorRecords(Guid reader) : ArquitecturaBase.Application.Interfaces.Channels.IStructuredRecordSource
    {
        public int Reads { get; private set; }

        public Task<ArquitecturaBase.Application.Models.StructuredData.StructuredRecordReadResult> ReadAsync(Guid actorUserId, string culture,
            IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new ArquitecturaBase.Application.Models.StructuredData.StructuredRecordReadResult(actorUserId == reader,
                new Dictionary<Guid, ArquitecturaBase.Application.Models.StructuredData.StructuredRecordReadReply>()));
        }
    }
}
