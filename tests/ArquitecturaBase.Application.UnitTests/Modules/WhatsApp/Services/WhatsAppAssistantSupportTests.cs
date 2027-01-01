using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppAssistantSupportTests
{
    private static readonly DateTime NowUtc = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly AssistantCapabilityReference SupportCapability = new("support.propose-request", 2);

    [Fact]
    public void Proposed_support_request_formats_problem_and_improvement_in_spanish_and_english_with_optional_photos()
    {
        var requestId = Guid.Parse("018f0000-0000-7000-8000-000000000301");
        var proposalId = Guid.Parse("018f0000-0000-7000-8000-000000000302");

        var problemEs = WhatsAppAssistantSupportText.FromProposal(
            requestId,
            proposalId,
            new("problem", "El Excel sale sin fotos", "Al exportar las respuestas no aparece la columna de fotos.", null),
            photoCount: 0,
            culture: "es");

        Assert.NotNull(problemEs);
        Assert.False(problemEs.AwaitsAnswer);
        Assert.Equal(
            string.Join("\n",
                "*Pedido al soporte de la app · Problema*",
                "*El Excel sale sin fotos*",
                "*Qué pasó:* Al exportar las respuestas no aparece la columna de fotos.",
                "Le llega al soporte de la app con tu nombre y tu correo."),
            problemEs.Body);
        Assert.Equal(["Crear pedido", "Cambiar algo"], problemEs.Buttons!.Select(button => button.Title));
        Assert.Equal(
            [
                WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Create),
                WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Change),
            ],
            problemEs.Buttons!.Select(button => button.Id));

        var improvementEs = WhatsAppAssistantSupportText.FromProposal(
            requestId,
            proposalId,
            new("improvement", "Sumar columna de fotos", "Que el Excel exportado incluya también las fotos.", null),
            photoCount: 2,
            culture: "es");

        Assert.NotNull(improvementEs);
        Assert.Equal(
            string.Join("\n",
                "*Pedido al soporte de la app · Mejora*",
                "*Sumar columna de fotos*",
                "*Qué necesitás:* Que el Excel exportado incluya también las fotos.",
                "Fotos: 2",
                "Le llega al soporte de la app con tu nombre y tu correo."),
            improvementEs.Body);

        var problemEn = WhatsAppAssistantSupportText.FromProposal(
            requestId,
            proposalId,
            new("problem", "Export fails", "Clicking export shows an error code.", null),
            photoCount: 1,
            culture: "en");

        Assert.NotNull(problemEn);
        Assert.Equal(
            string.Join("\n",
                "*Request to the app's support · Problem*",
                "*Export fails*",
                "*What happened:* Clicking export shows an error code.",
                "Photos: 1",
                "It goes to the app's support with your name and email."),
            problemEn.Body);
        Assert.Equal(["Create request", "Change something"], problemEn.Buttons!.Select(button => button.Title));
    }

    [Fact]
    public void Long_description_is_truncated_within_1024_characters_without_splitting_surrogate_pairs()
    {
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        // Place emoji pairs around the 1024 cut boundary to verify UTF-16 surrogate safety.
        var longDescription = new string('a', 900) + string.Concat(Enumerable.Repeat("📷", 80));

        var reply = WhatsAppAssistantSupportText.FromProposal(
            requestId,
            proposalId,
            new("problem", "No carga la pantalla de envíos", longDescription, null),
            photoCount: 3,
            culture: "es");

        Assert.NotNull(reply);
        Assert.True(reply.Body!.Length <= 1024);
        Assert.Contains("…\nFotos: 3\nLe llega al soporte de la app con tu nombre y tu correo.", reply.Body, StringComparison.Ordinal);
        // WhatsAppOutgoingMessage.CreateAssistantQuickReplies rejects lone surrogates and bodies > 1024.
        var outgoing = WhatsAppOutgoingMessage.CreateAssistantQuickReplies(
            Guid.CreateVersion7(), Guid.CreateVersion7(), requestId, reply.Body, reply.Buttons!, NowUtc, 0, "5493413654813", 1);
        Assert.Equal(reply.Body, outgoing.Body);
    }

    [Theory]
    [InlineData(null, "description", "es", "Contame qué pasó: qué estabas haciendo y qué salió. Mandalo por escrito o con un audio, y si tenés una captura, mandala también.", false)]
    [InlineData("problem", "description", "es", "Contame qué pasó: qué estabas haciendo y qué salió. Mandalo por escrito o con un audio, y si tenés una captura, mandala también.", false)]
    [InlineData("improvement", "description", "es", "Contame qué necesitás: qué querés hacer y cómo te ayudaría. Mandalo por escrito o con un audio, y si tenés una captura, mandala también.", false)]
    [InlineData("problem", "description", "en", "Tell me what happened: what you were doing and what came up. Send it in writing or with an audio, and if you have a screenshot, send it too.", false)]
    [InlineData("improvement", "description", "en", "Tell me what you need: what you want to do and how it would help you. Send it in writing or with an audio, and if you have a screenshot, send it too.", false)]
    [InlineData(null, "kind", "es", "¿Es algo que no anda o una mejora?", true)]
    [InlineData(null, "kind", "en", "Is it something that isn't working or an improvement?", true)]
    public void Missing_datum_asks_fixed_question_and_awaits_answer(
        string? kind, string missing, string culture, string expectedBody, bool hasButtons)
    {
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();

        var reply = WhatsAppAssistantSupportText.FromProposal(
            requestId,
            proposalId,
            new(kind, null, null, missing),
            photoCount: 0,
            culture: culture);

        Assert.NotNull(reply);
        Assert.True(reply.AwaitsAnswer);
        Assert.Equal(expectedBody, reply.Body);
        if (hasButtons)
        {
            Assert.Equal(2, reply.Buttons!.Count);
            Assert.All(reply.Buttons, button => Assert.True(WhatsAppAssistantSupportReplyCodec.TryParseKind(button.Id, out var parsed, out _) && parsed == requestId));
        }
        else
        {
            Assert.Null(reply.Buttons);
        }
    }

    [Fact]
    public void Reply_codec_parses_only_well_formed_support_button_ids()
    {
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        var encoded = WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Change);

        Assert.True(WhatsAppAssistantSupportReplyCodec.TryParse(encoded, out var r, out var p, out var action));
        Assert.Equal((requestId, proposalId, "change"), (r, p, action));
        Assert.False(WhatsAppAssistantSupportReplyCodec.TryParse("FORM_AUTHORING:" + encoded["SUPPORT_REQUEST:".Length..], out _, out _, out _));
        Assert.False(WhatsAppAssistantSupportReplyCodec.TryParse($"SUPPORT_REQUEST:{Guid.Empty:N}:{proposalId:N}:create", out _, out _, out _));
        Assert.False(WhatsAppAssistantSupportReplyCodec.TryParse($"SUPPORT_REQUEST:{requestId:N}:{proposalId:N}:other", out _, out _, out _));
    }

    [Fact]
    public async Task Agent_endpoints_and_validator_expose_support_case_and_allow_support_action_only_when_support_is_installed()
    {
        var offSupport = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.NotInstalled };
        var onSupport = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.Available };
        var supportActionCase = new WhatsAppAssistantCase(
            Guid.CreateVersion7(),
            "Reporta una falla técnica.",
            WhatsAppAssistantInputType.Any,
            true,
            new(WhatsAppAssistantActionKind.SupportRequest));

        var offHost = new AgentHost(offSupport);
        var readOff = await offHost.Service.GetAsync(Ct);
        Assert.Null(readOff.Value.SupportCase);

        var rejectedOff = await offHost.Service.UpdateAsync(AgentHost.Request(0, "es") with { Cases = [supportActionCase] }, Ct);
        var validation = Assert.IsType<ValidationError>(rejectedOff.Error);
        Assert.Contains("cases[0].action.kind", validation.Errors.Keys);

        var onHost = new AgentHost(onSupport);
        var readEs = await onHost.Service.GetAsync(Ct);
        Assert.Equal(new("Cuenta un problema con la app o pide una mejora.", true), readEs.Value.SupportCase);

        using (new CultureScope("en-US"))
        {
            var readEn = await onHost.Service.GetAsync(Ct);
            Assert.Equal(new("Reports a problem with the app or asks for an improvement.", true), readEn.Value.SupportCase);
        }

        var saved = await onHost.Service.UpdateAsync(
            AgentHost.Request(0, "es") with { Cases = [supportActionCase], SupportCaseActive = false }, Ct);
        Assert.True(saved.IsSuccess);
        Assert.Equal(new("Cuenta un problema con la app o pide una mejora.", false), saved.Value.SupportCase);
    }

    [Fact]
    public async Task Agent_capability_includes_support_case_for_model_only_when_support_is_installed_and_active()
    {
        var agentReader = new FakeWhatsAppAssistantAgentReader
        {
            Agent = new(1, "es", AgentHost.Profile(), [], WhatsAppAssistantAgentLimits.DefaultLimits, SupportCaseActive: true),
        };
        var supportReader = new FakeSupportAccessReader { Installed = true };
        var source = new WhatsAppAssistantAgentCapabilitySource(
            agentReader,
            new AgentHost.EmptyKnowledge(),
            new FakeWhatsAppAssistantHistoryReader(),
            new FakeWhatsAppAssistantReader(),
            new FakeTimeProvider(),
            supportReader);
        var context = new AssistantChannelContext("whatsapp-assistant", Guid.CreateVersion7(), Guid.CreateVersion7(), "es", "America/Argentina/Buenos_Aires",
            new([], []), [], [new("assistant_proposal", 2)]);

        var activeRead = await source.ExecuteAsync(new(Guid.CreateVersion7(), context, new(WhatsAppAssistantAgentCapabilitySource.AgentId, 1), "{}", []), Ct);
        var activePayload = Assert.IsType<WhatsAppAssistantAgentPayload>(activeRead.Value.Payload);
        Assert.Equal(new("Cuenta un problema con la app o pide una mejora.", "any", "supportRequest"), activePayload.SupportCase);

        agentReader.Agent = agentReader.Agent with { SupportCaseActive = false };
        var inactiveRead = await source.ExecuteAsync(new(Guid.CreateVersion7(), context, new(WhatsAppAssistantAgentCapabilitySource.AgentId, 1), "{}", []), Ct);
        Assert.Null(Assert.IsType<WhatsAppAssistantAgentPayload>(inactiveRead.Value.Payload).SupportCase);

        agentReader.Agent = agentReader.Agent with { SupportCaseActive = true };
        supportReader.Installed = false;
        var uninstalledRead = await source.ExecuteAsync(new(Guid.CreateVersion7(), context, new(WhatsAppAssistantAgentCapabilitySource.AgentId, 1), "{}", []), Ct);
        Assert.Null(Assert.IsType<WhatsAppAssistantAgentPayload>(uninstalledRead.Value.Payload).SupportCase);
    }

    [Fact]
    public async Task Automatic_context_requests_support_capability_only_when_allowed_active_and_without_a_spreadsheet()
    {
        var support = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.Available, CanRequest = true };
        var fixture = new WhatsAppAssistantContextFixture(support: support);
        fixture.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);

        // Without saved agent: included in automatic, omitted on spreadsheet turns and in Manual.
        var withoutAgent = (await fixture.Policy.CaptureAsync(fixture.Contact, null, Ct)).Value.Context;
        Assert.Contains(SupportCapability, withoutAgent.AllowedCapabilities);

        var spreadsheetTurn = (await fixture.Policy.CaptureAsync(fixture.Contact, null, Ct, spreadsheet: true)).Value.Context;
        Assert.DoesNotContain(SupportCapability, spreadsheetTurn.AllowedCapabilities);
        Assert.DoesNotContain(SupportCapability, fixture.Capabilities.ForFile(withoutAgent, Turn.SpreadsheetWithRequest).AllowedCapabilities);
        Assert.DoesNotContain(SupportCapability, fixture.Capabilities.ForFile(withoutAgent, Turn.SpreadsheetAlone).AllowedCapabilities);

        // With saved agent: included when SupportCaseActive is true, omitted when false without own support case, included when an active own case uses SupportRequest.
        fixture.Agents.Agent = new(1, "es", AgentHost.Profile(), [], WhatsAppAssistantAgentLimits.DefaultLimits, SupportCaseActive: false);
        var inactive = (await fixture.Policy.CaptureAsync(fixture.Contact, null, Ct)).Value.Context;
        Assert.DoesNotContain(SupportCapability, inactive.AllowedCapabilities);

        fixture.Agents.Agent = fixture.Agents.Agent with
        {
            Cases = [new(Guid.CreateVersion7(), "Pide ayuda con la app", WhatsAppAssistantInputType.Any, true, new(WhatsAppAssistantActionKind.SupportRequest))],
        };
        var ownActive = (await fixture.Policy.CaptureAsync(fixture.Contact, null, Ct)).Value.Context;
        Assert.Contains(SupportCapability, ownActive.AllowedCapabilities);

        // Manual never asks for support proposals.
        fixture.Contact.ChangeMode(WhatsAppConversationMode.Manual, fixture.Operator.Id, DateTime.UnixEpoch);
        var manual = (await fixture.Policy.CaptureAsync(fixture.Contact, fixture.Operator.Id, Ct)).Value.Context;
        Assert.DoesNotContain(SupportCapability, manual.AllowedCapabilities);
    }

    [Theory]
    [InlineData(SupportRequestChannelAvailability.NotInstalled)]
    [InlineData(SupportRequestChannelAvailability.Disabled)]
    [InlineData(SupportRequestChannelAvailability.Available)]
    public async Task Neither_version_is_offered_without_current_access(SupportRequestChannelAvailability availability)
    {
        var support = new NeutralSupportChannel { Availability = availability, CanRequest = false };
        var fixture = new WhatsAppAssistantContextFixture(support: support);
        fixture.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);

        var context = (await fixture.Policy.CaptureAsync(fixture.Contact, null, Ct)).Value.Context;
        Assert.DoesNotContain(context.AllowedCapabilities, capability => capability.Id == SupportCapability.Id);
        Assert.Equal(0, support.CreatedCount);
    }

    [Fact]
    public async Task Help_names_support_for_a_registered_sealed_version_only_while_still_authorized()
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Support.Installed = true;
        fixture.Support.Requesters.Add(fixture.Subject.Id);
        var agent = new WhatsAppAssistantAgentRow(1, "es", AgentHost.Profile(), [], WhatsAppAssistantAgentLimits.DefaultLimits, SupportCaseActive: true);
        AssistantChannelContext Context(int version) => new("whatsapp-assistant", fixture.Subject.Id, fixture.Subject.Id, "es", "UTC",
            new([], []), [SupportCapability with { Version = version }], [new("assistant_proposal", 2)]);

        Assert.True(await fixture.Capabilities.OffersSupportAsync(Context(2), agent, Ct));
        Assert.False(await fixture.Capabilities.OffersSupportAsync(Context(3), agent, Ct));
        fixture.Support.Requesters.Clear();
        Assert.False(await fixture.Capabilities.OffersSupportAsync(Context(2), agent, Ct));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Probar_previews_the_proposed_support_request_without_creating_it_and_hands_off_when_mixed(int sealedVersion)
    {
        var support = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.Available, CanRequest = true };
        var fixture = new WhatsAppAssistantContextFixture(support: support);
        var agent = new WhatsAppAssistantAgentRow(1, "es", AgentHost.Profile(), [], WhatsAppAssistantAgentLimits.DefaultLimits, SupportCaseActive: true);
        fixture.Agents.Agent = agent;
        var policy = new WhatsAppAssistantAgentTestPolicy(
            fixture.Recipients, fixture.Settings, new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, support, fixture.CannotHelp());
        var context = (await policy.ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value;
        Assert.Contains(SupportCapability, context.AllowedCapabilities);

        var turn = Guid.CreateVersion7();
        var proposal = new AssistantObservedProposal(
            turn,
            Guid.CreateVersion7(),
            SupportCapability with { Version = sealedVersion },
            new SupportRequestProposalPayload("problem", "No abre el listado", "Al entrar a envíos queda cargando.", null),
            AssistantCapabilityRole.SupportRequest);
        var singleOp = new AssistantOperationResponse(Guid.CreateVersion7(), "completed", proposal, null, null) { Proposals = [proposal] };

        var actions = await policy.ActionsAsync(singleOp, agent, context, Ct);
        var preview = Assert.Single(actions);
        Assert.Equal(WhatsAppAssistantActionKind.SupportRequest, preview.Kind);
        Assert.Equal("Cuenta un problema con la app o pide una mejora.", preview.CaseTitle);
        Assert.Contains("*Pedido al soporte de la app · Problema*", preview.Text, StringComparison.Ordinal);
        Assert.Equal(["Crear pedido", "Cambiar algo"], preview.Buttons);
        Assert.Equal(0, support.CreatedCount);

        var replyProposal = new AssistantObservedProposal(
            turn,
            Guid.CreateVersion7(),
            new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 2),
            new WhatsAppAssistantReplyPayload("cannotHelp", "fallback", null, null, "También pregunta otra cosa", null, null, null, null),
            AssistantCapabilityRole.None);
        var mixedOp = new AssistantOperationResponse(Guid.CreateVersion7(), "completed", proposal, null, null) { Proposals = [proposal, replyProposal] };
        var mixed = Assert.Single(await policy.ActionsAsync(mixedOp, agent, context, Ct));
        Assert.Equal((WhatsAppAssistantActionKind.Handoff, "replyNotAllowed"), (mixed.Kind, mixed.HandoffReasonCode));

        support.CanRequest = false;
        Assert.Empty(await policy.ActionsAsync(singleOp, agent, context, Ct));
        Assert.Equal(0, support.CreatedCount);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public async Task Support_policy_accepts_only_latest_proposal_buttons_keeps_agent_why_ignores_manual_and_hands_off_when_disabled(
        int sealedVersion, int offeredVersion)
    {
        var reader = new FakeWhatsAppAssistantReader();
        var agents = new FakeWhatsAppAssistantAgentReader();
        var support = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.Available, CanRequest = true };
        support.Offered = SupportCapability with { Version = offeredVersion };
        var original = SupportCapability with { Version = sealedVersion };
        var policy = new WhatsAppAssistantSupportPolicy(reader, agents, support, new FakeSupportOperations(), new FixedOrigin(new Uri("https://app.example.com")),
            new FakeTimeProvider(new DateTimeOffset(NowUtc)), new FakePhoneNumberParser(), new FakeWhatsAppSendQueue());

        var contactId = Guid.CreateVersion7();
        var subjectId = Guid.CreateVersion7();
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        var context = new AssistantChannelContext("whatsapp-assistant", subjectId, subjectId, "es", "America/Argentina/Buenos_Aires",
            new([], []), [original], [new("assistant_proposal", 1)]) { InteractionMode = AssistantInteractionMode.Assistant };
        var reference = new WhatsAppAssistantReferenceRow(
            requestId, contactId, Guid.CreateVersion7(), subjectId, subjectId, WhatsAppAssistantRequestKind.Automatic, 0, 1,
            System.Text.Json.JsonSerializer.Serialize(context, System.Text.Json.JsonSerializerOptions.Web),
            NowUtc.AddDays(30), WhatsAppAssistantRequestState.Sent, proposalId, null, Guid.CreateVersion7());
        reader.References[requestId] = reference;

        // Manual mode never sends a support proposal.
        var manualRef = reference with { Kind = WhatsAppAssistantRequestKind.Manual };
        var proposal = new AssistantObservedProposal(
            Guid.CreateVersion7(), proposalId, original, new SupportRequestProposalPayload("problem", "Falla", "No anda.", null),
            AssistantCapabilityRole.SupportRequest);
        var op = new AssistantOperationResponse(requestId, "completed", proposal, new("m", 1, "i", 1, NowUtc, "whatsapp-assistant"), null);
        var manualReply = await policy.PrepareProposalAsync(manualRef, op, context, Ct);
        Assert.Null(manualReply.Value!.Body);

        // Saved agent records «Por qué respondió esto» with SupportRequest action, or hands off when disabled.
        agents.Agent = new(1, "es", AgentHost.Profile(), [], WhatsAppAssistantAgentLimits.DefaultLimits, SupportCaseActive: true);
        Assert.True((await policy.PrepareProposalAsync(reference, op, context with { AllowedCapabilities = [] }, Ct)).IsFailure);
        var wrongRole = proposal with { Role = AssistantCapabilityRole.None };
        Assert.True((await policy.PrepareProposalAsync(reference, op with { Proposal = wrongRole }, context, Ct)).IsFailure);
        support.Offered = new("other.proposal", offeredVersion);
        Assert.True((await policy.PrepareProposalAsync(reference, op, context, Ct)).IsFailure);
        support.Offered = SupportCapability with { Version = offeredVersion };

        var prepared = (await policy.PrepareProposalAsync(reference, op, context, Ct)).Value!;
        var why = WhatsAppAssistantReplyRecordCodec.Parse(prepared.AssistantReplyJson)!;
        Assert.Equal((WhatsAppAssistantActionKind.SupportRequest, "Cuenta un problema con la app o pide una mejora."), (why.Kind, why.CaseTitle));

        agents.Agent = agents.Agent with { SupportCaseActive = false };
        var disabledHandoff = (await policy.PrepareProposalAsync(reference, op, context, Ct)).Value!;
        Assert.Equal("replyNotAllowed", disabledHandoff.HandOff!.ReasonCode);

        // Latest proposal button vs stale button.
        reader.LatestSupportRequest = requestId;
        var changeTap = new WhatsAppAssistantChoiceRow(
            Guid.CreateVersion7(), "wamid.1", WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Change), NowUtc);
        var changeOutcome = await policy.ReplyTapAsync(contactId, changeTap, Ct);
        Assert.Equal(("Contame qué cambio, por escrito o con un audio.", (Guid?)requestId, false),
            (changeOutcome.Body, changeOutcome.ChangeRequestId, changeOutcome.StaleNotice));

        reader.LatestSupportRequest = Guid.CreateVersion7();
        var staleOutcome = await policy.ReplyTapAsync(contactId, changeTap, Ct);
        Assert.Equal(("Esa propuesta ya cambió. Usá los botones de la última.", (Guid?)null, true),
            (staleOutcome.Body, staleOutcome.ChangeRequestId, staleOutcome.StaleNotice));
    }

    // AB-352: the request can come second of what the model proposed (Derivar off, or next to a «No responder»): its button still finds it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_tap_sends_proposal_and_eligible_photos_to_port_and_formats_each_fixed_reply(bool second)
    {
        var reader = new FakeWhatsAppAssistantReader();
        var agents = new FakeWhatsAppAssistantAgentReader();
        var support = new NeutralSupportChannel { Availability = SupportRequestChannelAvailability.Available, CanRequest = true };
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 5, 0, TimeSpan.Zero));
        var operations = new FakeSupportOperations();
        var policy = new WhatsAppAssistantSupportPolicy(
            reader,
            agents,
            support,
            operations,
            new FixedOrigin(new Uri("https://app.example.com")),
            clock,
            new FakePhoneNumberParser(),
            new FakeWhatsAppSendQueue());

        var contactId = Guid.CreateVersion7();
        var subjectId = Guid.CreateVersion7();
        var requestId = Guid.Parse("0193a5c2-0000-7000-8000-000000000001");
        var proposalId = Guid.CreateVersion7();
        var context = new AssistantChannelContext("whatsapp-assistant", subjectId, subjectId, "es", "America/Argentina/Buenos_Aires",
            new([], []), [SupportCapability], [new("assistant_proposal", 1)]) { InteractionMode = AssistantInteractionMode.Assistant };
        var reference = new WhatsAppAssistantReferenceRow(
            requestId, contactId, Guid.CreateVersion7(), subjectId, subjectId, WhatsAppAssistantRequestKind.Automatic, 0, 1,
            System.Text.Json.JsonSerializer.Serialize(context, System.Text.Json.JsonSerializerOptions.Web),
            NowUtc.AddDays(30), WhatsAppAssistantRequestState.Sent, proposalId, null, Guid.CreateVersion7());
        reader.References[requestId] = reference;
        reader.LatestSupportRequest = requestId;
        var photo1Id = Guid.CreateVersion7();
        var duplicateId = Guid.CreateVersion7();
        var tooBigId = Guid.CreateVersion7();
        var photo2Id = Guid.CreateVersion7();
        reader.SupportPhotos[requestId] =
        [
            new(photo1Id, WhatsAppReceivedDocumentPreparationPolicy.Key(photo1Id, ArquitecturaBase.Application.Models.StructuredData.StructuredDocumentKind.Jpeg), 120_000, new string('1', 64)),
            new(duplicateId, WhatsAppReceivedDocumentPreparationPolicy.Key(duplicateId, ArquitecturaBase.Application.Models.StructuredData.StructuredDocumentKind.Jpeg), 120_000, new string('1', 64)),
            new(tooBigId, WhatsAppReceivedDocumentPreparationPolicy.Key(tooBigId, ArquitecturaBase.Application.Models.StructuredData.StructuredDocumentKind.Png), 6 * 1024 * 1024, new string('2', 64)),
            new(photo2Id, WhatsAppReceivedDocumentPreparationPolicy.Key(photo2Id, ArquitecturaBase.Application.Models.StructuredData.StructuredDocumentKind.Png), 240_000, new string('3', 64)),
        ];

        var proposal = new AssistantObservedProposal(
            Guid.CreateVersion7(),
            proposalId,
            SupportCapability,
            new SupportRequestProposalPayload("problem", "No carga el tablero", "Queda en blanco al entrar.", null), AssistantCapabilityRole.SupportRequest);
        operations.Completed[requestId] = new(requestId, "completed", proposal, new("m", 1, "i", 1, NowUtc, "whatsapp-assistant"), null);

        // Proposal preview counts only the 2 valid unique photos <= 5 MiB.
        var prepared = (await policy.PrepareProposalAsync(reference, operations.Completed[requestId], context, Ct)).Value!;
        Assert.Contains("\nFotos: 2\n", prepared.Body, StringComparison.Ordinal);

        if (second)
        {
            var other = new AssistantObservedProposal(proposal.TurnId, Guid.CreateVersion7(), new("whatsapp.reply", 2),
                new WhatsAppAssistantReplyPayload("noReply", "fallback", null, null, "Saludo", null, null, null, null), AssistantCapabilityRole.None);
            operations.Completed[requestId] = operations.Completed[requestId] with { Proposal = other, Proposals = [other, proposal] };
        }

        var createTap = new WhatsAppAssistantChoiceRow(
            Guid.CreateVersion7(), "wamid.create", WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Create), NowUtc);

        var createdId = Guid.Parse("0193a5d7-0000-7000-8000-000000000099");
        support.NextCreateResult = Result.Success(new SupportRequestCreatedResponse(createdId, "SOP-132"));
        var withKey = await policy.ReplyTapAsync(contactId, createTap, Ct);
        Assert.Equal($"Listo: tu pedido es SOP-132. Lo seguís en la app: https://app.example.com/soporte/{createdId:D}", withKey.Body);
        var sentRequest = Assert.Single(support.CreatedRequests);
        Assert.Equal((subjectId, SupportRequestKind.Problem, "whatsapp", proposalId, 2),
            (sentRequest.RequesterUserId, sentRequest.Kind, sentRequest.ChannelOrigin, sentRequest.ProposalId, sentRequest.Captures.Count));
        Assert.Equal(["image/jpeg", "image/png"], sentRequest.Captures.Select(item => item.ContentType));

        support.NextCreateResult = Result.Success(new SupportRequestCreatedResponse(createdId, null));
        var withoutKey = await policy.ReplyTapAsync(contactId, createTap, Ct);
        Assert.Equal($"Listo: creé tu pedido al soporte. El número lo ves en la app: https://app.example.com/soporte/{createdId:D}", withoutKey.Body);

        support.NextCreateResult = Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.AlreadyCreated(createdId, "SOP-132"));
        var duplicate = await policy.ReplyTapAsync(contactId, createTap, Ct);
        Assert.Equal("Ese pedido ya lo creé: es SOP-132.", duplicate.Body);

        // 12:05 UTC + 3420s (57 min) = 13:02 UTC = 10:02 America/Argentina/Buenos_Aires (-03:00).
        support.NextCreateResult = Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.RateLimited(10, 57 * 60));
        var limited = await policy.ReplyTapAsync(contactId, createTap, Ct);
        Assert.Equal("Llegaste al tope de 10 pedidos por hora. Probá de nuevo a las 10:02.", limited.Body);

        support.NextCreateResult = Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.Forbidden);
        var forbidden = await policy.ReplyTapAsync(contactId, createTap, Ct);
        Assert.Equal("Tu cuenta ya no puede pedir ayuda al soporte desde acá.", forbidden.Body);
    }

    [Fact]
    public async Task Create_tap_after_the_number_changed_its_account_answers_like_without_permission_and_creates_nothing()
    {
        var reader = new FakeWhatsAppAssistantReader { CurrentLink = false };
        var support = new NeutralSupportChannel
        {
            NextCreateResult = Result.Success(new SupportRequestCreatedResponse(Guid.CreateVersion7(), "SOP-132")),
        };
        var operations = new FakeSupportOperations();
        var policy = new WhatsAppAssistantSupportPolicy(
            reader,
            new FakeWhatsAppAssistantAgentReader(),
            support,
            operations,
            new FixedOrigin(new Uri("https://app.example.com")),
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 5, 0, TimeSpan.Zero)),
            new FakePhoneNumberParser(),
            new FakeWhatsAppSendQueue());
        var contactId = Guid.CreateVersion7();
        var subjectId = Guid.CreateVersion7();
        var requestId = Guid.CreateVersion7();
        var proposalId = Guid.CreateVersion7();
        var context = new AssistantChannelContext("whatsapp-assistant", subjectId, subjectId, "es", "America/Argentina/Buenos_Aires",
            new([], []), [SupportCapability], [new("assistant_proposal", 1)]) { InteractionMode = AssistantInteractionMode.Assistant };
        reader.References[requestId] = new WhatsAppAssistantReferenceRow(
            requestId, contactId, Guid.CreateVersion7(), subjectId, subjectId, WhatsAppAssistantRequestKind.Automatic, 0, 1,
            System.Text.Json.JsonSerializer.Serialize(context, System.Text.Json.JsonSerializerOptions.Web),
            NowUtc.AddDays(30), WhatsAppAssistantRequestState.Sent, proposalId, null, Guid.CreateVersion7());
        reader.LatestSupportRequest = requestId;
        operations.Completed[requestId] = new(requestId, "completed",
            new AssistantObservedProposal(Guid.CreateVersion7(), proposalId, SupportCapability,
                new SupportRequestProposalPayload("problem", "No carga el tablero", "Queda en blanco al entrar.", null),
                AssistantCapabilityRole.SupportRequest),
            new("m", 1, "i", 1, NowUtc, "whatsapp-assistant"), null);
        var createTap = new WhatsAppAssistantChoiceRow(
            Guid.CreateVersion7(), "wamid.create", WhatsAppAssistantSupportReplyCodec.Encode(requestId, proposalId, WhatsAppAssistantSupportReplyCodec.Create), NowUtc);

        var outcome = await policy.ReplyTapAsync(contactId, createTap, Ct);

        // H20: nothing is created for an account that no longer has this number; the number hears it, as without permission.
        Assert.Equal(("Tu cuenta ya no puede pedir ayuda al soporte desde acá.", true, (Guid?)requestId),
            (outcome.Body, outcome.LinkChanged, outcome.Reference?.RequestId));
        Assert.Empty(support.CreatedRequests);
    }

    private sealed class NeutralSupportChannel : ISupportRequestChannel
    {
        public AssistantCapabilityReference Offered { get; set; } = SupportCapability;
        public SupportRequestChannelAvailability Availability { get; set; } = SupportRequestChannelAvailability.Available;
        public bool CanRequest { get; set; } = true;
        public int CreatedCount => CreatedRequests.Count;
        public List<SupportRequestCreationRequest> CreatedRequests { get; } = [];
        public Result<SupportRequestCreatedResponse> NextCreateResult { get; set; } =
            Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.NotInstalled);

        public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Availability == SupportRequestChannelAvailability.Available
                ? new SupportRequestAccess(Availability, CanRequest, Offered, new(5, 5 * 1024 * 1024, 120, 4000))
                : new SupportRequestAccess(Availability, false, null, SupportRequestLimits.None));

        public Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken)
        {
            CreatedRequests.Add(request);
            return Task.FromResult(NextCreateResult);
        }
    }

    private sealed class FixedOrigin(Uri? value) : ArquitecturaBase.Application.Interfaces.Integrations.Identity.IPublicOrigin
    {
        public Uri? Value => value;
    }

    private sealed class FakeSupportOperations : IAssistantOperations
    {
        public Dictionary<Guid, AssistantOperationResponse> Completed { get; } = [];
        public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new AssistantAvailabilityResponse("available"));
        public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
        public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Completed.TryGetValue(requestId, out var response)
                ? Result.Success(response)
                : Result.Failure<AssistantOperationResponse>(Error.NotFound("Assistant.Operation.NotFound", "Not found.")));
    }

    private sealed class FakeSupportAccessReader : IWhatsAppSupportAccessReader
    {
        public bool Installed { get; set; }
        public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Installed
                ? new SupportRequestAccess(SupportRequestChannelAvailability.Available, true, SupportCapability, new(5, 5 * 1024 * 1024, 120, 4000))
                : SupportRequestAccess.NotInstalled);
    }

    private sealed class AgentHost
    {
        public AgentsStore Agents { get; } = new();
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public WhatsAppAssistantAgentService Service { get; }

        public AgentHost(ISupportRequestChannel support)
        {
            var readPolicy = new WhatsAppAssistantAgentReadPolicy(
                Agents,
                new FakeAssistantForms(),
                new EmptyKnowledge(),
                new WhatsAppAssistantSuggestionFixture.Operations(UnitOfWork),
                support);
            Service = new(
                Agents,
                RequestValidators.For(new UpdateWhatsAppAssistantAgentRequestValidator()),
                UnitOfWork,
                readPolicy,
                new FakeWhatsAppAssistantAgentCache(),
                NullLogger<WhatsAppAssistantAgentService>.Instance);
        }

        public static UpdateWhatsAppAssistantAgentRequest Request(long revision, string culture) => new(
            revision,
            culture,
            Profile(),
            [],
            WhatsAppAssistantAgentLimits.DefaultLimits);

        public static WhatsAppAssistantProfile Profile() => new(
            "Asistente",
            "Soy el asistente.",
            "Cercano.",
            "Responde consultas.",
            "No da precios.",
            new("Te paso con una persona del equipo.", "I'll hand you over to someone on the team."));

        public sealed class EmptyKnowledge : IBusinessKnowledgeSource
        {
            public Task<BusinessKnowledge> ReadAsync(string culture, CancellationToken cancellationToken) =>
                Task.FromResult(BusinessKnowledge.NotInstalled);
        }

        public sealed class AgentsStore : IWhatsAppAssistantAgentRepository, IWhatsAppAssistantAgentReader
        {
            public WhatsAppAssistantAgent? Main { get; private set; }
            public Task LockAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            public Task<WhatsAppAssistantAgent?> GetMainAsync(CancellationToken cancellationToken) => Task.FromResult(Main);
            public void Add(WhatsAppAssistantAgent agent) => Main = agent;
            public Task<WhatsAppAssistantAgentRow?> FindMainAsync(CancellationToken cancellationToken) =>
                Task.FromResult(Main is { } agent
                    ? new WhatsAppAssistantAgentRow(agent.Revision, agent.OriginalCulture, agent.Profile, agent.Cases, agent.Limits, agent.SupportCaseActive)
                    : null);
            public Task<IReadOnlyList<WhatsAppAssistantTestRecipientRow>> ListTestRecipientsAsync(string? search, bool withEmail, int limit, CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlyList<WhatsAppAssistantTestRecipientRow>>([]);
        }
    }
}
