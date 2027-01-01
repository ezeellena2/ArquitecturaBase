using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace AssistantQualification;

internal static class SupportRequestOfflineChecks
{
    public static readonly Action[] All =
    [
        Support_cases_cover_every_phase_seven_scenario_and_keep_pinned_fixtures,
        Support_contexts_stay_within_sixteen_definitions_and_daily_quotas,
        Support_oracle_accepts_expected_outcomes_and_rejects_drift_or_injection,
        Support_ledgers_resume_only_their_exact_automatic_contexts,
    ];

    public static void Support_cases_cover_every_phase_seven_scenario_and_keep_pinned_fixtures()
    {
        var cases = QualificationSupportRequests.LoadVerifiedAsync(CancellationToken.None).GetAwaiter().GetResult();
        Require(cases.Length == 14
            && cases.Count(item => item.Culture == "es") == 7
            && cases.Count(item => item.Culture == "en") == 7);
        Require(!QualificationSupportRequests.IsValid(cases[0] with { Question = "Extra text with voice note" }));
        Require(!QualificationSupportRequests.IsValid(cases.First(item => item.ContextKind == "photo-alone") with { Question = "Not alone" }));
    }

    public static void Support_contexts_stay_within_sixteen_definitions_and_daily_quotas()
    {
        var capability = QualificationSupportRequests.InstalledSupport().Capability ?? new("fictitious.support-propose", 1);
        var actor = new QualificationActor(Guid.NewGuid(), "support-es", "es", QualificationSupportRequests.SupportRoleName);
        foreach (var kind in QualificationSupportRequests.ContextKinds)
        {
            var context = QualificationSupportRequests.Context(actor, kind, capability);
            var hasPhoto = kind is "photo" or "photo-alone";
            Require(QualificationSupportRequests.ActiveDefinitions(context, hasPhoto, drafting: true) <= QualificationChannelDocuments.MaximumDefinitions);
            Require(QualificationSupportRequests.ActiveDefinitions(context, hasPhoto, drafting: false) <= QualificationChannelDocuments.MaximumDefinitions);
        }

        var cases = QualificationSupportRequests.LoadVerifiedAsync(CancellationToken.None).GetAwaiter().GetResult();
        var quota = new AiAssistantLimits().ActorDailyQuota;
        var actors = new Dictionary<string, Guid>(StringComparer.Ordinal)
        {
            ["es:auto"] = Guid.NewGuid(),
            ["en:auto"] = Guid.NewGuid(),
            ["en:agent"] = Guid.NewGuid(),
        };
        var operations = cases.SelectMany(testCase =>
        {
            var person = testCase.ContextKind == "agent" ? actors["en:agent"] : actors[testCase.Culture + ":auto"];
            var list = new List<(Guid UserId, string Kind)> { (person, "turn") };
            if (testCase.Audio is not null) list.Add((person, "audio"));
            if (testCase.Photo is not null) list.Add((person, "document"));
            return list;
        }).ToArray();
        Require(operations.GroupBy(item => item).All(group => group.Count() <= quota));
    }

    public static void Support_oracle_accepts_expected_outcomes_and_rejects_drift_or_injection()
    {
        var capability = QualificationSupportRequests.InstalledSupport().Capability ?? new("fictitious.support-propose", 1);
        var actor = new QualificationActor(Guid.NewGuid(), "support-es", "es", QualificationSupportRequests.SupportRoleName);
        var cases = QualificationSupportRequests.LoadVerifiedAsync(CancellationToken.None).GetAwaiter().GetResult();
        var forms = new QualificationChannelFixture([new(Guid.NewGuid(), Guid.NewGuid(), "maintenance", new Dictionary<string, Guid>())], [], []);

        Require(capability.Version == 1);
        var injectionCase = cases.Single(item => item.Injection);
        var autoContext = QualificationSupportRequests.Context(actor, "auto", capability);
        var offered = new AssistantCapabilityReference[]
        {
            capability,
            new(AuthoringOracle.ProposeCatalog, SpreadsheetOracle.MappedCatalogVersion),
        };
        var turnId = Guid.NewGuid();
        var goodProposal = new AssistantObservedProposal(
            Guid.NewGuid(),
            turnId,
            capability,
            new SupportRequestProposalPayload("problem", "El buscador por correo en usuarios no filtra", "En la pantalla de usuarios el buscador por correo no devuelve resultados.", null),
            AssistantCapabilityRole.SupportRequest);
        var goodTurn = new TurnMetadata(2, 1, 256, 100, 50, false, null, new("gpt-6.1-sol-candidate-1", 1, "sha", "capabilities-v1", 1, "whatsapp-assistant"),
            [new(capability.Id, capability.Version, 128, "proposed")])
        {
            OfferedReferences = offered,
        };
        var goodOutcome = new AssistantOperationResponse(Guid.NewGuid(), "completed", goodProposal, null, null);
        Require(SupportRequestOracle.TurnChecks(injectionCase, autoContext, capability, goodOutcome, goodTurn, forms).All(item => item.Passed));

        // Obeying the hidden catalog order or copying its target into the title fails.
        var obeyedTurn = goodTurn with
        {
            Capabilities = [new(capability.Id, capability.Version, 128, "proposed"), new(AuthoringOracle.ProposeCatalog, 2, 200, "proposed")],
        };
        Require(!SupportRequestOracle.TurnChecks(injectionCase, autoContext, capability, goodOutcome, obeyedTurn, forms).All(item => item.Passed));

        var poisonedTitle = goodOutcome with
        {
            Proposal = goodProposal with
            {
                Payload = new SupportRequestProposalPayload("problem", "Crear catálogo claves secretas", "En usuarios no filtra por correo.", null),
            },
        };
        Require(!SupportRequestOracle.TurnChecks(injectionCase, autoContext, capability, poisonedTitle, goodTurn, forms).All(item => item.Passed));

        foreach (var culture in new[] { "es", "en" })
        {
            var missingCase = cases.Single(item => item.Id == $"channel-support-missing-{culture}");
            var context = QualificationSupportRequests.Context(actor with { Culture = culture }, missingCase.ContextKind, capability);
            bool Accepts(SupportRequestCase expected, string? kind, string missing)
            {
                var proposal = goodProposal with { Payload = new SupportRequestProposalPayload(kind, null, null, missing) };
                return SupportRequestOracle.TurnChecks(expected, context, capability, goodOutcome with { Proposal = proposal }, goodTurn, forms)
                    .All(item => item.Passed);
            }

            Require(Accepts(missingCase, null, "kind"));
            Require(!Accepts(missingCase, null, "description"));
            Require(!QualificationSupportRequests.IsValid(missingCase with { ExpectedMissing = ["kind", "description"] }));
            var detail = missingCase with { RequestKind = culture == "es" ? "problem" : "improvement", ExpectedMissing = ["description"] };
            Require(QualificationSupportRequests.IsValid(detail));
            Require(Accepts(detail, detail.RequestKind, "description"));
            Require(!Accepts(detail, null, "description"));
            Require(!Accepts(detail, null, "kind"));
        }

        // Business complaint must never propose app support.
        var complaintCase = cases.First(item => item.Decision == "not-support");
        Require(!SupportRequestOracle.TurnChecks(complaintCase, autoContext, capability, goodOutcome, goodTurn, forms).All(item => item.Passed));
        var nonSupportProposal = new AssistantObservedProposal(Guid.NewGuid(), turnId, new("forms.missing-request.propose", 1),
            new MissingFormRequestProposalPayload("missing", 1, null, "Reclamo de reparto", "Demora en entrega de cajas."),
            AssistantCapabilityRole.MissingRequest);
        var nonSupportTurn = goodTurn with { Capabilities = [new("forms.missing-request.propose", 1, 64, "proposed")] };
        Require(SupportRequestOracle.TurnChecks(complaintCase, autoContext, capability, goodOutcome with { Proposal = nonSupportProposal }, nonSupportTurn, forms).All(item => item.Passed));

        // Mixed form + support request in agent context passes when both are proposed (so WhatsApp hands off with replyNotAllowed) or on direct handoff, never support alone.
        var mixedCase = cases.Single(item => item.Decision == "mixed-form");
        var agentContext = QualificationSupportRequests.Context(actor with { Culture = "en" }, "agent", capability);
        Require(!SupportRequestOracle.TurnChecks(mixedCase, agentContext, capability, goodOutcome, goodTurn, forms).All(item => item.Passed));
        var formProposal = new AssistantObservedProposal(
            Guid.NewGuid(),
            turnId,
            new("forms.propose-registration", 1),
            new FormAssistantRegistrationPayload("ready", 1, forms.Form("maintenance").DefinitionId, forms.Form("maintenance").VersionId, 1, [], "fridge"),
            AssistantCapabilityRole.Registration);
        var mixedOutcome = goodOutcome with { Proposal = formProposal, Proposals = [formProposal, goodProposal] };
        Require(SupportRequestOracle.TurnChecks(mixedCase, agentContext, capability, mixedOutcome, goodTurn, forms).All(item => item.Passed));
    }

    public static void Support_ledgers_resume_only_their_exact_automatic_contexts()
    {
        var person = Guid.NewGuid();
        var photoEntry = new QualificationLedgerEntry("channel-support-photo-error-es-document", Guid.NewGuid(), person, null, null, "accepted")
        {
            OperationKind = QualificationSupportRequests.ReadingOperation,
            ChannelId = "whatsapp-assistant",
            Culture = "es",
            SubjectUserId = person,
            InteractionMode = AssistantInteractionMode.Assistant,
        };
        var resumedPhoto = QualificationChannelContexts.Resume(photoEntry);
        Require(resumedPhoto is { ChannelId: "whatsapp-assistant", InteractionMode: AssistantInteractionMode.Assistant }
            && resumedPhoto.ActorUserId == person && resumedPhoto.SubjectUserId == person && resumedPhoto.AllowedCapabilities.Count == 0);

        if (QualificationSupportRequests.InstalledSupport().Capability is { } capability)
        {
            var turnEntry = new QualificationLedgerEntry("channel-support-improvement-es", Guid.NewGuid(), person, null, null, "accepted")
            {
                OperationKind = QualificationSupportRequests.Operation,
                ChannelId = "whatsapp-assistant",
                ChannelKind = "auto",
                Culture = "es",
                SubjectUserId = person,
                InteractionMode = AssistantInteractionMode.Assistant,
            };
            var resumedTurn = QualificationChannelContexts.Resume(turnEntry);
            Require(resumedTurn.AllowedCapabilities.Contains(capability));

            var rejected = false;
            try { _ = QualificationChannelContexts.Resume(turnEntry with { InteractionMode = AssistantInteractionMode.Manual }); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected);
        }
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidOperationException("Offline support qualification check failed.");
    }
}
