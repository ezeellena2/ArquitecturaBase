using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

// I4: a deployment raises the version of a module's capability and keeps the earlier one registered. What the earlier version sealed is
// still found, replayed, taken by the worker and cancelled with the context the module builds after the raise: a received document's
// extraction (Formularios) and a turn of the person's conversation (WhatsApp), with the ids and the shape each one sends, without importing
// either module. The raise is simulated with a fictitious version 2 next to the module's real version 1.
[Collection(ApiTestGroup.Name)]
public sealed class AiAssistantSealedVersionTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_forms_extraction_sealed_with_the_earlier_version_of_its_capability_is_recovered_after_raising_it()
    {
        await using var scenario = await CreateAsync("forms.documents.form");
        var actor = await ActorAsync(scenario, ["formdocuments.review"]);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        // The reviewer's extraction for one fixed form, as Formularios seals it with the request.
        var context = new AssistantChannelContext("forms-documents", actor, null, "en", "UTC", new(["formdocuments.review"], []),
            [new("forms.documents.form", 1), new("forms.documents.propose-entry", 1)], [new("assistant_proposal", 1)])
            { FocusDefinitionId = Guid.NewGuid(), ChannelConversationId = Guid.NewGuid() };
        var reading = new StructuredDocument("receipt.pdf", StructuredDocumentKind.Pdf, "application/pdf", 4096, new string('d', 64), 1,
            new StructuredDocumentReading(StructuredDocumentReadability.Readable, null, "en", "Fictitious transfer", false));
        var request = new AssistantOperationRequest(Guid.NewGuid(), context, "Load this document", now.AddMinutes(-1), now.AddHours(1))
            { Attachment = AssistantAttachmentInput.ForDocument("private/documents/" + Guid.NewGuid().ToString("N"), "receipt.pdf", now.AddDays(7), reading) };

        await AssertRecoveredAsync(scenario, request, "forms.documents.form");
    }

    [Fact]
    public async Task A_whatsapp_turn_sealed_with_the_earlier_version_of_its_capability_is_recovered_after_raising_it()
    {
        await using var scenario = await CreateAsync("whatsapp.no-reply");
        var actor = await ActorAsync(scenario, []);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        // The person's own conversation after a capture, as WhatsApp seals it with its reference.
        var context = new AssistantChannelContext("whatsapp-assistant", actor, actor, "en", "UTC", new([], []),
            [new("whatsapp.offered-forms", 1), new("whatsapp.no-reply", 1), new("whatsapp.decline-form", 1)], [new("assistant_proposal", 1)])
            { InteractionMode = AssistantInteractionMode.Assistant, SourceRecordId = Guid.NewGuid() };
        var request = new AssistantOperationRequest(Guid.NewGuid(), context, "A form response was captured.", now.AddMinutes(-1), now.AddHours(1));

        await AssertRecoveredAsync(scenario, request, "whatsapp.no-reply");
    }

    // I4, review: a turn sealed before the deployment that raises its capability is run by the copy after the raise with the version it
    // sealed, which that copy keeps registered, and closes well; the raised one (fictitious, it rejects every call) never runs.
    [Fact]
    public async Task A_turn_sealed_before_raising_its_capability_runs_the_sealed_version_after_the_raise()
    {
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary");
        var requestId = Guid.NewGuid();
        await scenario.SubmitAsync(requestId, "How many users are there?");
        await using var raised = scenario.CreateAdditionalHost(services =>
            services.AddSingleton<IAssistantCapabilitySource>(new RaisedVersionAssistantSource("users.summary", 2)));

        Assert.True(await raised.Services.GetRequiredService<AiAssistantCoordinator>().ProcessNextAsync(Ct));

        using var turn = await scenario.Client.GetAsync($"/api/ai/assistant/turns/{requestId}", Ct);
        Assert.Equal("completed", (await turn.ReadJsonAsync()).GetProperty("state").GetString());
        // The tool the provider asked for answered with its evidence, and the provider closed on it.
        Assert.Equal(2, scenario.Handler.Requests.Count);
    }

    // Simulate the previous writer on a pending turn, checking the version actually emitted on acceptance.
    private static async Task RestoreEarlierInstructionsAsync(AiAssistantExecutionScenario scenario, Guid requestId, int written, int earlier)
    {
        var original = $"\"instructionsVersion\":{written}";
        var replacement = $"\"instructionsVersion\":{earlier}";
        var changed = await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlAsync($"""
            UPDATE "AiAssistantTurns" SET "ExecutionProfileJson" = replace("ExecutionProfileJson", {original}, {replacement})
            WHERE "RequestId" = {requestId} AND strpos("ExecutionProfileJson", {original}) > 0
            """, Ct));
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Home_runs_and_recovers_the_instructions_sealed_on_acceptance(int version)
    {
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary");
        var requestId = Guid.NewGuid();
        await scenario.SubmitAsync(requestId, "How many users are there?");
        if (version == 2) await RestoreEarlierInstructionsAsync(scenario, requestId, 3, 2);

        Assert.True(await scenario.ProcessNextAsync());
        using var turn = await scenario.Client.GetAsync($"/api/ai/assistant/turns/{requestId}", Ct);
        Assert.Equal("completed", (await turn.ReadJsonAsync()).GetProperty("state").GetString());
        Assert.Equal(2, scenario.Handler.Requests.Count);
        Assert.All(scenario.Handler.Requests, request =>
            Assert.Contains($"versión {version}", request.GetProperty("instructions").GetString(), StringComparison.Ordinal));
    }

    // AB-352: both directions, with the module's real versions. Only the drafted reply advances to version 3.
    [Theory]
    [InlineData(2, 1, "cannotHelp")]
    [InlineData(2, 1, "greeting")]
    [InlineData(1, 2, "noReply")]
    [InlineData(2, 1, "draft")]
    [InlineData(2, 1, "draft", 2)]
    [InlineData(2, 3, "draft")]
    [InlineData(3, 2, "draft", 2)]
    [InlineData(3, 2, "draft", 2, "en")]
    public async Task A_whatsapp_reply_sealed_by_either_copy_is_run_closed_and_read_by_the_other(
        int sealedVersion, int offeredVersion, string kind, int instructions = 1, string culture = "es")
    {
        var emptyForms = culture == "es" && sealedVersion == 3;
        if (emptyForms) Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null, "Requires the forms module.");
        var text = emptyForms ? "No hay formularios disponibles para cargar desde acá."
            : culture == "en" ? "I cannot verify which forms are available here." : DraftedText;
        var provider = new ReplyProvider(kind, text);
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "whatsapp.reply", services =>
        {
            services.RemoveAll<ILlmConversationClient>();
            services.AddSingleton<ILlmConversationClient>(provider);
        });
        var actor = await ActorAsync(scenario, ["whatsapp.configureassistant"]);
        using (var saved = await scenario.Client.PutAsJsonAsync("/api/whatsapp/assistant-agent", Agent(), Ct))
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        AssistantChannelContext Context(int version)
        {
            var agentVersion = version == 3 ? 2 : version;
            return new("whatsapp-assistant", actor, actor, culture, "UTC", new([], []),
                [new("whatsapp.reply", agentVersion), new("whatsapp.draft-reply", version), new("whatsapp.agent-knowledge", 1)], [new("assistant_proposal", 2)])
                {
                    InteractionMode = AssistantInteractionMode.Assistant,
                    PreloadedCapabilities = emptyForms ? [new("whatsapp.agent", agentVersion), new("forms.assistant-candidates", 1)]
                        : [new("whatsapp.agent", agentVersion)],
                };
        }
        var message = emptyForms ? "Hola, quiero llenar un formulario. Gracias." : culture == "en" ? "Hi, can I fill in a form?" : "¿Quién ganó el partido?";
        var request = new AssistantOperationRequest(Guid.NewGuid(), Context(sealedVersion), message, now.AddMinutes(-1), now.AddHours(1));

        var accepted = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().SubmitAsync(request, Ct));
        Assert.True(accepted.IsSuccess, accepted.IsFailure ? accepted.Error.Code : null);
        if (instructions == 1) await RestoreEarlierInstructionsAsync(scenario, request.RequestId, 2, 1);
        var replay = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>()
            .SubmitAsync(request with { Context = Context(offeredVersion) }, Ct));
        Assert.True(replay.IsSuccess, replay.IsFailure ? replay.Error.Code : null);
        Assert.Equal(request.RequestId, replay.Value.RequestId);
        Assert.True(await scenario.ProcessNextAsync());
        var read = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>()
            .GetAsync(Context(offeredVersion), request.RequestId, Ct));

        Assert.True(read.IsSuccess, read.IsFailure ? read.Error.Code : null);
        Assert.Equal(("completed", (string?)null), (read.Value.State, read.Value.FailureCode));
        Assert.Equal(instructions, read.Value.Provenance!.InstructionsVersion);
        Assert.Contains(culture == "en" ? $"version {instructions}" : $"versión {instructions}", provider.Instructions, StringComparison.Ordinal);
        if (instructions == 2) Assert.Contains(culture == "en" ? "MM/dd/yyyy" : "dd/MM/yyyy", provider.Instructions, StringComparison.Ordinal);
        Assert.Contains(culture == "en" ? "business time zone UTC" : "zona del negocio UTC", provider.Message, StringComparison.Ordinal);
        Assert.Equal(sealedVersion == 3, provider.DraftDescription!.Contains("no forms available", StringComparison.Ordinal));
        Assert.Equal(sealedVersion == 3, provider.DraftDescription.Contains("regular hours", StringComparison.Ordinal));
        if (emptyForms)
        {
            using var reads = JsonDocument.Parse(provider.Preloaded!.Split('\n', 2)[1]);
            var candidates = reads.RootElement[1].GetProperty("result").GetProperty("payload");
            Assert.True(candidates.GetProperty("isComplete").GetBoolean());
            Assert.Empty(candidates.GetProperty("forms").EnumerateArray());
        }
        var proposal = Assert.Single(read.Value.Proposals);
        var draft = kind == "draft";
        Assert.Equal(new AssistantCapabilityReference(draft ? "whatsapp.draft-reply" : "whatsapp.reply", sealedVersion), proposal.Capability);
        var payload = JsonSerializer.SerializeToElement(proposal.Payload, proposal.Payload.GetType(), JsonSerializerOptions.Web);
        Assert.Equal((draft ? text : kind, "fallback"), (payload.GetProperty(draft ? "text" : "kind").GetString(), payload.GetProperty("caseSource").GetString()));
        // And the instructions of the agent it sealed: the first one leaves without a reply what no case covers.
        Assert.Equal(sealedVersion == 1, provider.Preloaded!.Contains("anything else gets noReply", StringComparison.Ordinal));
        // The model got the tools of the version its turn sealed: only the second one knows these kinds.
        Assert.Equal(sealedVersion != 1, provider.OfferedSchema!.Contains("cannotHelp", StringComparison.Ordinal));
    }

    // The provider chooses the words. We verify the instructions, the structured decisions and the preserved conversation.
    [Theory]
    [InlineData("es", "problem", 1)]
    [InlineData("en", "improvement", 1)]
    [InlineData("es", "problem", 2)]
    [InlineData("en", "improvement", 2)]
    public async Task Support_uses_the_sealed_guidance_and_recovers_the_review_and_correction_across_versions(
        string culture, string kind, int instructions)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var access = await services.GetRequiredService<ISupportRequestChannel>().FindAccessAsync(Guid.Empty, Ct);
        Assert.SkipUnless(access.IsInstalled, "Requires the support module.");
        var offered = Assert.IsType<AssistantCapabilityReference>(access.ProposeCapability);
        Assert.Equal(2, offered.Version);
        var definition = Assert.Single(services.GetServices<IAssistantCapabilitySource>().SelectMany(source => source.Definitions),
            item => item.Id == offered.Id && item.Version == offered.Version);
        var provider = new AiAssistantContinuationProviderDouble(offered.Id);
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, offered.Id, collection =>
        {
            collection.RemoveAll<ILlmConversationClient>();
            collection.AddSingleton<ILlmConversationClient>(provider);
        });
        var actor = await ActorAsync(scenario, definition.RequiredPermissions.Actor);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var es = culture == "es";
        AssistantChannelContext Context(int version) => new("whatsapp-assistant", actor, actor, culture, "UTC", new([], []),
            [offered with { Version = version }], [new("assistant_proposal", 1)]) { InteractionMode = AssistantInteractionMode.Assistant };

        async Task<Guid> RunAsync(int version, Guid? previous, string message, SupportRequestProposalPayload input, string? expectedMissing)
        {
            var other = Context(3 - version);
            var request = new AssistantOperationRequest(Guid.NewGuid(), Context(version), message, now.AddMinutes(-1), now.AddHours(1))
                { PreviousRequestId = previous };
            provider.Arguments = JsonSerializer.Serialize(input, JsonSerializerOptions.Web);
            var accepted = await scenario.ScopeAsync(sp => sp.GetRequiredService<IAssistantOperations>().SubmitAsync(request, Ct));
            Assert.True(accepted.IsSuccess, accepted.IsFailure ? accepted.Error.Code : null);
            if (instructions == 1) await RestoreEarlierInstructionsAsync(scenario, request.RequestId, 2, 1);
            var replay = await scenario.ScopeAsync(sp => sp.GetRequiredService<IAssistantOperations>().SubmitAsync(request with { Context = other }, Ct));
            Assert.Equal(request.RequestId, replay.Value.RequestId);
            Assert.True(await scenario.ProcessNextAsync());
            var read = await scenario.ScopeAsync(sp => sp.GetRequiredService<IAssistantOperations>().GetAsync(other, request.RequestId, Ct));
            Assert.Equal(("completed", (string?)null), (read.Value.State, read.Value.FailureCode));
            var proposal = Assert.Single(read.Value.Proposals);
            Assert.Equal(offered with { Version = version }, proposal.Capability);
            Assert.Equal(AssistantCapabilityRole.SupportRequest, proposal.Role);
            Assert.Equal(input with { Missing = expectedMissing }, Assert.IsType<SupportRequestProposalPayload>(proposal.Payload));

            var call = provider.Requests[^2];
            Assert.StartsWith(message, call.Messages[^1].Text, StringComparison.Ordinal);
            Assert.Equal(instructions, read.Value.Provenance!.InstructionsVersion);
            Assert.Contains(es ? $"versión {instructions}" : $"version {instructions}", call.SystemPrompt, StringComparison.Ordinal);
            var guidance = Assert.Single(call.Tools, tool => tool.Name == offered.Id).Description;
            Assert.Contains("conversation language", guidance, StringComparison.Ordinal);
            Assert.Contains("questions directed at the business", guidance, StringComparison.Ordinal);
            Assert.Equal(version == 1, guidance.Contains("with kind set if clear or null", StringComparison.Ordinal));
            foreach (var rule in new[] { "ask for the kind first", "even if the description is also missing", "keep the kind and details",
                "without asking again", "review it in chat", "both title and description directly and concisely", "third person", "Never invent steps" })
                Assert.Equal(version == 2, guidance.Contains(rule, StringComparison.Ordinal));
            return request.RequestId;
        }

        var first = await RunAsync(2, null, es ? "Necesito pedir soporte para la app." : "I need app support.",
            new(null, null, null, "description"), "kind");
        var detail = await RunAsync(2, first, es ? "Un problema" : "An improvement", new(kind, null, null, "description"), "description");
        var title = es ? "No abre el informe" : "Filter by date";
        var text = es ? "No puedo abrir el informe." : "I need to filter by date.";
        var complete = await RunAsync(1, detail, text, new(kind, title, text, null), null);
        Assert.Contains(kind, provider.Requests[^2].Messages[^2].Text, StringComparison.Ordinal);
        var change = es ? "Solo en el celular." : "Only in reports.";
        await RunAsync(2, complete, change, new(kind, title, text + " " + change, null), null);
        Assert.Contains(title, provider.Requests[^2].Messages[^2].Text, StringComparison.Ordinal);
        Assert.Contains(text, provider.Requests[^2].Messages[^2].Text, StringComparison.Ordinal);
        Assert.Equal(8, provider.Requests.Count);

        var pending = new AssistantOperationRequest(Guid.NewGuid(), Context(2), text, now.AddMinutes(-1), now.AddHours(1));
        Assert.True((await scenario.ScopeAsync(sp => sp.GetRequiredService<IAssistantOperations>().SubmitAsync(pending, Ct))).IsSuccess);
        Assert.True((await scenario.ScopeAsync(sp => sp.GetRequiredService<IAssistantOperations>().CancelAsync(Context(1), pending.RequestId, Ct))).IsSuccess);
        Assert.False(await scenario.ProcessNextAsync());
        Assert.Equal(8, provider.Requests.Count);
    }

    [Fact]
    public async Task The_channel_recognizes_a_catalog_proposal_observed_and_recovered_with_its_earlier_sealed_version()
    {
        var recognizes = factory.Services.GetService<RecognizesChannelTerminal>();
        Assert.SkipUnless(recognizes is not null && factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "This composition requires both the conversation channel and the forms module.");
        const string id = "forms.authoring.propose-catalog";
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, id);
        var actor = await ActorAsync(scenario, ["formcatalogs.read", "formcatalogs.manage"]);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        AssistantChannelContext Context(int version) => new("whatsapp-assistant", actor, actor, "es", "UTC", new([], []),
            [new(id, version)], [new("assistant_proposal", 1)]) { InteractionMode = AssistantInteractionMode.Assistant };
        var request = new AssistantOperationRequest(Guid.NewGuid(), Context(1), "Armá un catálogo de colores.", now.AddMinutes(-1), now.AddHours(1));
        var accepted = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().SubmitAsync(request, Ct));
        Assert.True(accepted.IsSuccess, accepted.IsFailure ? accepted.Error.Code : null);

        var claimed = await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantDispatchService>().ClaimAsync(Ct));
        var claim = Assert.IsType<AiAssistantClaimResponse>(claimed.Value);
        var prepared = await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantExecutionService>().PrepareAsync(claim, Ct));
        Assert.True(prepared.IsSuccess);
        const string arguments = """{"name":"Colores","description":"Colores disponibles","valueType":"text","code":"Código","option":"Color","fields":[]}""";
        var step = await AdvanceAsync(prepared.Value, new("tools", [new("catalog", id, arguments)], "opaque", new(10, 2)));
        var observed = Assert.Single(step.Context.Proposals);
        Assert.Equal(new AssistantCapabilityReference(id, 1), observed.Capability);
        Assert.Equal(AssistantCapabilityRole.Authoring, observed.Role);
        Assert.True(recognizes(observed));
        Assert.True((await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantDispatchService>().RecordProgressAsync(claim, step, Ct))).IsSuccess);
        var selection = JsonSerializer.Serialize(new { proposalId = observed.Id });
        var close = await AdvanceAsync(step.Context, new("tools", [new("select", "assistant_proposal", selection)], null, new(4, 1)));
        Assert.True((await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantDispatchService>().CompleteAsync(claim, close, Ct))).IsSuccess);

        var read = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().GetAsync(Context(2), request.RequestId, Ct));
        Assert.True(read.IsSuccess, read.IsFailure ? read.Error.Code : null);
        var recovered = Assert.Single(read.Value.Proposals);
        Assert.Equal((observed.Id, observed.Capability, observed.Role), (recovered.Id, recovered.Capability, recovered.Role));
        Assert.True(recognizes(recovered));
        Assert.False(recognizes(recovered with { Role = AssistantCapabilityRole.None }));

        async Task<AiAssistantAdvanceResponse> AdvanceAsync(AiAssistantExecutionContextResponse context, LlmConversationResponse response)
        {
            Assert.True((await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantDispatchService>().BeginProviderStepAsync(claim, Ct))).Value);
            var advanced = await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantExecutionService>().AdvanceAsync(context, response, Ct));
            Assert.True(advanced.IsSuccess, advanced.IsFailure ? advanced.Error.Code : null);
            return advanced.Value;
        }
    }

    private const string DraftedText = "No sé quién ganó el partido. Te puedo pasar con una persona.";

    private static object Agent() => new
    {
        expectedRevision = 0, originalCulture = "es",
        profile = new { name = "Asistente", introduction = "Soy el asistente.", tone = "Cercano.", does = "Responde consultas.", doesNot = "No da precios.",
            handoffMessage = new { es = "Te paso con una persona.", en = (string?)null } },
        cases = Array.Empty<object>(),
        limits = new { blockedTopics = Array.Empty<string>(), cannotPromise = "", maxReplyLength = 400, dailyReplyLimit = 10, dailyOfferLimit = 2,
            allowedActions = new[] { "SendForm", "ExactText", "DraftedReply", "AskButtons", "Handoff", "NoReply" },
            maxSpreadsheetLoads = 3, maxDocumentPages = 10, declinedReofferDays = (int?)null },
    };

    // Proposes one reply of the given kind and closes on it.
    private sealed class ReplyProvider(string kind, string text) : ILlmConversationClient
    {
        public string? DraftDescription { get; private set; }
        public string? Message { get; private set; }
        public string? OfferedSchema { get; private set; }
        public string? Instructions { get; private set; }
        public string? Preloaded { get; private set; }

        public Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
        {
            if (OfferedSchema is null)
            {
                Instructions = request.SystemPrompt;
                Assert.Equal(["whatsapp.reply", "whatsapp.draft-reply", "whatsapp.agent-knowledge", "assistant_proposal"],
                    request.Tools.Select(tool => tool.Name));
                DraftDescription = Assert.Single(request.Tools, tool => tool.Name == "whatsapp.draft-reply").Description;
                Message = request.Messages[^1].Text;
                OfferedSchema = Assert.Single(request.Tools, tool => tool.Name == "whatsapp.reply").ParametersJson;
                Preloaded = request.Messages[0].Text;
                if (kind == "draft")
                {
                    var draft = JsonSerializer.Serialize(new { caseSource = "fallback", caseId = (Guid?)null, text, reason = "Ningún caso encaja.", usedFactIds = Array.Empty<string>() });
                    return Task.FromResult<Result<LlmConversationResponse>>(new LlmConversationResponse("tools", [new("draft", "whatsapp.draft-reply", draft)], "opaque", new(10, 2)));
                }

                var reply = JsonSerializer.Serialize(new { caseSource = "fallback", caseId = (Guid?)null, kind, handoffReason = (string?)null, reason = "Ningún caso encaja." });
                return Task.FromResult<Result<LlmConversationResponse>>(new LlmConversationResponse("tools", [new("reply", "whatsapp.reply", reply)], "opaque", new(10, 2)));
            }

            using var result = JsonDocument.Parse(Assert.Single(request.ToolResults).ResultJson);
            var proposalIds = new[] { result.RootElement.GetProperty("proposalId").GetGuid() };
            return Task.FromResult<Result<LlmConversationResponse>>(new LlmConversationResponse("tools",
                [new("terminal", "assistant_proposal", JsonSerializer.Serialize(new { proposalIds }))], null, new(4, 1)));
        }
    }

    private static async Task AssertRecoveredAsync(AiAssistantExecutionScenario scenario, AssistantOperationRequest request, string capabilityId)
    {
        var accepted = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().SubmitAsync(request, Ct));
        Assert.True(accepted.IsSuccess, accepted.IsFailure ? accepted.Error.Code : null);
        // After the deployment the module builds its context with the raised version.
        var raised = request.Context with { AllowedCapabilities = request.Context.AllowedCapabilities
            .Select(capability => capability.Id == capabilityId ? capability with { Version = 2 } : capability).ToArray() };
        Assert.Contains(request.Context.AllowedCapabilities, capability => capability == new AssistantCapabilityReference(capabilityId, 1));

        var found = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().GetAsync(raised, request.RequestId, Ct));
        var replayed = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>()
            .SubmitAsync(request with { Context = raised }, Ct));
        var claimed = await scenario.ScopeAsync(services => services.GetRequiredService<IAiAssistantDispatchService>().ClaimAsync(Ct));
        var canceled = await scenario.ScopeAsync(services => services.GetRequiredService<IAssistantOperations>().CancelAsync(raised, request.RequestId, Ct));

        Assert.True(found.IsSuccess, found.IsFailure ? found.Error.Code : null);
        Assert.Equal((request.RequestId, "pending"), (found.Value.RequestId, found.Value.State));
        Assert.True(replayed.IsSuccess, replayed.IsFailure ? replayed.Error.Code : null);
        Assert.Equal(request.RequestId, replayed.Value.RequestId);
        Assert.Equal(request.RequestId, claimed.Value?.RequestId);
        Assert.True(canceled.IsSuccess, canceled.IsFailure ? canceled.Error.Code : null);
    }

    private Task<AiAssistantExecutionScenario> CreateAsync(string capabilityId) =>
        AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, capabilityId, services =>
        {
            services.AddSingleton<IAssistantCapabilitySource>(new RaisedVersionAssistantSource(capabilityId, 2));
            services.PostConfigure<AiAssistantOptions>(options => options.ModelProfiles = options.ModelProfiles
                .Where(profile => profile.Provider == AiProvider.OpenAI && profile.Model == "fictional-model")
                .Select(profile => profile with { Id = "fixture-model", Version = 1 }).ToArray());
        });

    // The scenario's operator, with the module's permissions its capabilities need.
    private static async Task<Guid> ActorAsync(AiAssistantExecutionScenario scenario, IReadOnlyCollection<string> permissions)
    {
        var actor = Guid.Parse(scenario.Client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        if (permissions.Count == 0) return actor;
        const string roleName = "Module operator";
        var created = await scenario.ScopeAsync(services => services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, "Integration module operator", permissions, ct);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct));
        Assert.True(created.IsSuccess);

        var granted = await scenario.ScopeAsync(services => services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            await services.GetRequiredService<IUserRepository>().SetRolesAsync(actor, ["Assistant operator", roleName], ct);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct));
        Assert.True(granted.IsSuccess);
        return actor;
    }
}
