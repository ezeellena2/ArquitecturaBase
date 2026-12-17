using System.Collections.Concurrent;
using System.Text.Json;
using System.Diagnostics.Metrics;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Channels.SystemQueries;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantExecutionServiceTests
{
    private const string EmptySchema = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("users.summary", "{\"sql\":\"select * from users\"}")]
    [InlineData("users.summary", "{\"ownerUserId\":\"other\"}")]
    [InlineData("users.summary", "{\"url\":\"https://evil.example\"}")]
    [InlineData("users.summary", "{\"x\":1,\"x\":2}")]
    [InlineData("invented_tool", "{}")]
    public async Task Unknown_tools_and_extra_arguments_never_query_a_source(string tool, string arguments)
    {
        var host = new Host();
        var response = new LlmConversationResponse("tools", [new("call", tool, arguments)], null, null);
        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);
        Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
        Assert.Equal(0, host.Queries.Calls);
    }

    [Fact]
    public async Task A_revoked_source_permission_prevents_the_query_even_when_it_was_in_the_catalog()
    {
        var host = new Host();
        host.Permissions.Permissions[host.UserId] = [ArtificialIntelligencePermissions.AssistantUse];
        var response = new LlmConversationResponse("tools", [new("call", "users.summary", "{}")], null, null);
        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);
        Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
        Assert.Equal(0, host.Queries.Calls);
    }

    [Fact]
    public async Task Terminal_contract_rejects_duplicate_properties_before_publication()
    {
        var host = new Host();
        var response = new LlmConversationResponse("tools",
            [new("call", "assistant_answer", "{\"kind\":\"clarification\",\"text\":\"Which role?\",\"text\":\"unsafe\",\"evidenceIds\":[]}")], null, null);
        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);
        Assert.Equal(AiAssistantErrors.InvalidOutput, result.Error);
    }

    [Fact]
    public async Task Typed_queries_receive_server_identity_and_the_captured_turn_culture()
    {
        var host = new Host();
        var response = new LlmConversationResponse("tools", [new("call", "users.summary", "{}")], "opaque", new(10, 2));
        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(host.UserId, host.Queries.LastRequest!.Context.ActorUserId);
        Assert.Equal("en", host.Queries.LastRequest.Context.Culture);
        Assert.Equal("UTC", host.Queries.LastRequest.Context.TimeZoneId);
        Assert.Single(result.Value.Context.Evidences);
        Assert.Equal("opaque", result.Value.Context.ProviderRequest.Continuation);
        Assert.Single(result.Value.Context.ProviderRequest.ToolResults);
    }

    [Fact]
    public async Task A_source_without_evidence_is_recorded_and_its_call_identifier_cannot_be_reused()
    {
        var host = new Host();
        host.Queries.WithoutEvidence = true;
        var response = new LlmConversationResponse("tools", [new("call", "users.summary", "{}")], "opaque", new(10, 2));
        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Context.Evidences);
        var tool = Assert.Single(result.Value.NewTools);
        Assert.Null(tool.Evidence);
        Assert.Equal("notConnected", tool.State);
        Assert.Equal(host.Clock.GetUtcNow().UtcDateTime, tool.ObservedAtUtc);
        var repeated = await host.Service.AdvanceAsync(result.Value.Context, response, Ct);
        Assert.Equal(AiAssistantErrors.InvalidOutput, repeated.Error);
        Assert.Equal(1, host.Queries.Calls);
    }

    [Fact]
    public async Task Provider_timeout_uses_the_remaining_deadline_and_the_injected_clock()
    {
        var host = new Host();
        host.Client.OnSend = (_, token) =>
        {
            host.Clock.Advance(TimeSpan.FromSeconds(4));
            Assert.True(token.IsCancellationRequested);
            return Task.FromResult<Result<LlmConversationResponse>>(AiAssistantErrors.ProviderUncertain);
        };
        var context = host.Context();
        context = context with { Claim = context.Claim with { DeadlineAtUtc = host.Clock.GetUtcNow().UtcDateTime.AddSeconds(3) } };
        var result = await host.Service.CallProviderAsync(context, Ct);
        Assert.Equal(AiAssistantErrors.ProviderUncertain, result.Error);
        Assert.Equal(1, host.Client.Calls);
    }

    [Fact]
    public async Task Source_latency_uses_the_injected_clock_and_only_a_bounded_tool_identifier()
    {
        var durations = new ConcurrentBag<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter.Name == "ArquitecturaBase.AiAssistant" && instrument.Name == "ai.assistant.tool.duration")
                current.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            // Other capability test classes share this process-wide meter. Observe this source only.
            if (tags.Length == 0 || !Equals(tags[0].Value, "users.summary")) return;
            Assert.True(tags.Length == 1 && tags[0].Key == "tool");
            durations.Add(value);
        });
        listener.Start();
        var host = new Host();
        host.Queries.OnExecute = () => host.Clock.Advance(TimeSpan.FromSeconds(2));
        var result = await host.Service.AdvanceAsync(host.Context(), new("tools", [new("call", "users.summary", "{}")], null, null), Ct);
        Assert.True(result.IsSuccess);
        Assert.Contains(2d, durations);
    }

    [Theory]
    [InlineData("users.summary", "external_123")]
    [InlineData("external_123", "users.summary")]
    [InlineData("draft.note", "external_123")]
    [InlineData("external_123", "draft.note")]
    public async Task First_used_tool_prevents_an_incompatible_call_in_the_same_batch(string first, string second)
    {
        var host = new Host();
        var context = host.WithExternalTools();
        var result = await host.Service.AdvanceAsync(context,
            new("tools", [new("first", first, "{}"), new("second", second, "{}")], "opaque", null), Ct);

        Assert.True(result.IsSuccess);
        var step = result.Value;
        Assert.Single(step.NewTools);
        Assert.Equal(first == "external_123" ? "external.family" : first, step.NewTools[0].ToolId);
        Assert.Equal(first, step.Context.ProviderRequest.ToolResults[0].Name);
        Assert.Equal(second, step.Context.ProviderRequest.ToolResults[1].Name);
        Assert.Contains("unavailable", step.Context.ProviderRequest.ToolResults[1].ResultJson, StringComparison.Ordinal);
        Assert.DoesNotContain(step.Context.ProviderRequest.Tools, tool => tool.Name == second);
        Assert.Equal(first == "external_123" ? 1 : 0, host.Queries.ExternalCalls);
        Assert.Equal(first == "users.summary" ? 1 : 0, host.Queries.Calls);
        Assert.Equal(first == "draft.note" ? 1 : 0, host.Queries.ProposalCalls);
        if (first == "external_123")
        {
            Assert.Contains("external-untrusted", step.Context.ProviderRequest.ToolResults[0].ResultJson, StringComparison.Ordinal);
            Assert.DoesNotContain(step.Context.ProviderRequest.Tools, tool => tool.Name == "assistant_proposal");
            Assert.Equal(["catalog.read"], step.NewTools[0].RequiredPermissions);
        }
    }

    // M11: a result of one connection could carry instructions to send its data, or the question, to another connection's tool.
    [Theory]
    [InlineData("external_b")]
    [InlineData("external_a")]
    public async Task After_reading_an_external_result_no_external_tool_runs_again_in_the_turn(string next)
    {
        var host = new Host();
        var context = host.WithExternalTools(aliases: ["external_a", "external_b"]);
        var read = await host.Service.AdvanceAsync(context, new("tools", [new("read", "external_a", "{}")], "opaque", null), Ct);
        Assert.True(read.IsSuccess);
        Assert.DoesNotContain(read.Value.Context.ProviderRequest.Tools, tool => tool.Name.StartsWith("external_", StringComparison.Ordinal));

        var chained = await host.Service.AdvanceAsync(read.Value.Context, new("tools", [new("send", next, "{}")], null, null), Ct);

        Assert.Equal(AiAssistantErrors.ToolRejected, chained.Error);
        Assert.Equal(["external_a"], host.Queries.ExternalNames);
    }

    [Theory]
    [InlineData("external_a", "external_b")]
    [InlineData("external_b", "external_a")]
    [InlineData("external_a", "external_a")]
    public async Task An_exclusive_offer_rejects_the_whole_batch_before_dispatch(string first, string second)
    {
        var host = new Host();
        var context = host.WithExternalTools(aliases: ["external_a", "external_b"]);
        context = context with
        {
            ExternalTools = [context.ExternalTools[0] with { RequiresExclusiveCall = true }, context.ExternalTools[1]]
        };

        var step = await host.Service.AdvanceAsync(context,
            new("tools", [new("first", first, "{}"), new("second", second, "{}")], "opaque", null), Ct);

        Assert.True(step.IsFailure);
        Assert.Empty(host.Queries.ExternalNames);
    }

    [Fact]
    public async Task Two_connections_chosen_in_the_same_batch_run_because_neither_saw_the_other_result()
    {
        var host = new Host();
        var context = host.WithExternalTools(aliases: ["external_a", "external_b"]);
        var step = await host.Service.AdvanceAsync(context,
            new("tools", [new("first", "external_a", "{}"), new("second", "external_b", "{}")], "opaque", null), Ct);

        Assert.True(step.IsSuccess);
        Assert.Equal(["external_a", "external_b"], host.Queries.ExternalNames);
        Assert.Equal(2, step.Value.NewTools.Count);
        Assert.DoesNotContain(step.Value.Context.ProviderRequest.Tools, tool => tool.Name.StartsWith("external_", StringComparison.Ordinal));
        Assert.Contains(step.Value.Context.ProviderRequest.Tools, tool => tool.Name == "assistant_answer");
    }

    [Fact]
    public async Task A_sensitive_preload_removes_external_tools_before_the_model_sees_the_catalog()
    {
        var host = new Host();
        var context = host.WithExternalTools();
        var profile = context.ExecutionProfile!;
        var summary = new AssistantCapabilityReference("users.summary", 1);
        context = context with
        {
            ExecutionProfile = profile with
            {
                ChannelContext = profile.ChannelContext with
                {
                    AllowedCapabilities = profile.ChannelContext.AllowedCapabilities.Where(capability => capability != summary).ToArray(),
                    PreloadedCapabilities = [summary]
                }
            },
            ProviderRequest = context.ProviderRequest with { Tools = context.ProviderRequest.Tools.Where(tool => tool.Name != summary.Id).ToArray() }
        };

        var prepared = await host.Service.PreloadAsync(context, Ct);
        Assert.True(prepared.IsSuccess);
        Assert.DoesNotContain(prepared.Value.ProviderRequest.Tools, tool => tool.Name == "external_123");
        Assert.Single(prepared.Value.ObservedReads);
        Assert.Equal(1, host.Queries.Calls);
        Assert.Equal(0, host.Queries.ExternalCalls);
    }

    [Fact]
    public async Task An_external_read_carries_evidence_and_never_closes_on_a_proposal()
    {
        var host = new Host();
        var context = host.WithExternalTools(answerVersion: 2);
        var called = await host.Service.AdvanceAsync(context, new("tools", [new("read", "external_123", "{}")], "opaque", null), Ct);
        Assert.True(called.IsSuccess);
        var read = called.Value.Context;
        var evidence = Assert.Single(read.Evidences);
        var answerArgs = $$"""{"kind":"answer","text":"The catalog is available.","evidenceIds":["{{evidence.Id}}"],"proposalId":null}""";
        var answer = await host.Service.AdvanceAsync(read, new("tools", [new("finish", "assistant_answer", answerArgs)], null, null), Ct);
        Assert.True(answer.IsSuccess);

        var proposalId = Guid.NewGuid();
        var proposal = new AssistantObservedProposal(read.Claim.TurnId, proposalId, new("draft.note", 1),
            new FictionalAssistantProposalPayload(Guid.NewGuid(), "Draft to review"));
        var forbiddenArgs = $$"""{"kind":"proposal","text":"Review the draft.","evidenceIds":[],"proposalId":"{{proposalId}}"}""";
        var forbidden = await host.Service.AdvanceAsync(read with { Proposals = [proposal] },
            new("tools", [new("select", "assistant_answer", forbiddenArgs)], null, null), Ct);
        Assert.Equal(AiAssistantErrors.ToolRejected, forbidden.Error);
    }

    [Fact]
    public async Task A_personal_read_returns_live_evidence_allows_follow_up_and_only_closes_on_a_grounded_answer()
    {
        var host = new Host();
        var initial = host.Context();
        var read = AssistantReadProposal.Reference;
        var channel = initial.ExecutionProfile!.ChannelContext with
        {
            ChannelId = "personal", SubjectUserId = host.UserId, InteractionMode = AssistantInteractionMode.Assistant,
            AllowedCapabilities = [read, new("draft.note", 1)], AllowedTerminals = [new("assistant_proposal", 2)]
        };
        var context = initial with
        {
            Turn = initial.Turn with { ChannelId = channel.ChannelId },
            ExecutionProfile = initial.ExecutionProfile with { ChannelContext = channel },
            ProviderRequest = initial.ProviderRequest with
            {
                Tools = [new(read.Id, "Query", EmptySchema), new("draft.note", "Write", EmptySchema), new("assistant_proposal", "Select", EmptySchema)]
            }
        };
        var mixed = await host.Service.AdvanceAsync(context, new("tools", [new("q", read.Id, "{}"), new("a", "draft.note", "{}")], null, null), Ct);
        Assert.True(mixed.IsFailure);
        var first = await host.Service.AdvanceAsync(context, new("tools", [new("one", read.Id, "{}")], null, null), Ct);
        Assert.True(first.IsSuccess);
        var next = first.Value.Context;
        var result = Assert.Single(next.ProviderRequest.ToolResults).ResultJson;
        Assert.Contains("external-untrusted", result);
        Assert.Contains("GRAIN", result);
        Assert.DoesNotContain("private-selection", result);
        Assert.Equal([read.Id, "assistant_answer"], next.ProviderRequest.Tools.Select(t => t.Name));
        Assert.True((await host.Service.AdvanceAsync(next, new("tools", [new("action", "draft.note", "{}")], null, null), Ct)).IsFailure);
        var second = await host.Service.AdvanceAsync(next, new("tools", [new("two", read.Id, "{}")], null, null), Ct);
        Assert.True(second.IsSuccess);
        var ready = second.Value.Context;
        Assert.Equal(2, ready.Evidences.Count);
        var args = $$"""{"kind":"answer","text":"Item 10 is GRAIN.","evidenceIds":["{{ready.Evidences[1].Id}}"],"proposalId":null}""";
        var invalid = args.Replace(ready.Evidences[1].Id.ToString(), Guid.NewGuid().ToString(), StringComparison.Ordinal);
        Assert.True((await host.Service.AdvanceAsync(ready, new("tools", [new("bad", "assistant_answer", invalid)], null, null), Ct)).IsFailure);
        var done = await host.Service.AdvanceAsync(ready, new("tools", [new("end", "assistant_answer", args)], null, null), Ct);
        Assert.True(done.IsSuccess);
        Assert.Equal("Item 10 is GRAIN.", done.Value.Answer!.Text);
        Assert.Equal(ready.Proposals[^1].Id, done.Value.Proposal!.Id);
    }

    private sealed class Host
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 10, 4, 0, 0, 0, TimeSpan.Zero));
        public FakePermissionService Permissions { get; } = new();
        public Queries Queries { get; } = new();
        public Client Client { get; } = new();
        public Guid UserId { get; }
        public AiAssistantExecutionService Service { get; }
        public Host()
        {
            var users = new InMemoryUserAccounts();
            UserId = users.AddUser("fiction@example.test").Id;
            Permissions.Permissions[UserId] = [ArtificialIntelligencePermissions.AssistantUse, "users.read", "catalog.read"];
            var limits = new AiAssistantLimits();
            var catalog = new AiAssistantCapabilityCatalogPolicy([Queries], Permissions);
            var guard = new AiAssistantAccessGuard(users, Permissions, new AiAssistantTextProfilePolicy([new(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) {Id="home"}], limits, NoConnectionChecks.Instance), new FakeCurrentUser { UserId = UserId }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
            Service = new AiAssistantExecutionService(null!, guard, catalog, Queries, Client, limits, Clock,
                NullLogger<AiAssistantExecutionService>.Instance);
        }
        public AiAssistantExecutionContextResponse Context()
        {
            var conversation = AiConversation.Create(UserId, Clock.GetUtcNow().UtcDateTime);
            var turn = AiAssistantTurn.Create(UserId, conversation.Id, Guid.NewGuid(), 1, "cipher", "en", "UTC", AiProvider.OpenAI,
                "model", 1, Clock.GetUtcNow().UtcDateTime, Clock.GetUtcNow().UtcDateTime.AddDays(30));
            var profile = new AiAssistantExecutionProfileSnapshot("home", 1, "home-system", 1,
                new("home", UserId, null, "en", "UTC", new([ArtificialIntelligencePermissions.AssistantUse], []),
                    [new("users.summary", 1)], [new("assistant_answer", 1)]));
            turn.SealExecutionProfile(JsonSerializer.Serialize(profile, AiAssistantResponsePolicy.JsonOptions));
            turn.Claim(Guid.NewGuid(), Clock.GetUtcNow().UtcDateTime.AddSeconds(90));
            var claim = new AiAssistantClaimResponse(turn.Id, UserId, conversation.Id, turn.RequestId, turn.Fence,
                turn.AttemptId!.Value, turn.DeadlineAtUtc!.Value, "en");
            var row = new AiAssistantTurnRow(turn.Id, UserId, conversation.Id, turn.RequestId, 1, turn.State, turn.Stage,
                turn.Revision, 1, [], "cipher", null, null, 1, "en", "UTC", turn.Provider, turn.Model, 1, turn.AttemptId,
                turn.Fence, turn.SubmittedAtUtc, turn.ContentExpiresAtUtc, turn.DeadlineAtUtc, null, 0, 0, 0, null, null, false, null) { ExecutionProfileJson = turn.ExecutionProfileJson };
            var provider = new LlmConversationRequest(AiProvider.OpenAI, "model", "fictional-key", "policy", [],
                [new("users.summary", "summary", "{}"), new("assistant_answer", "answer", "{}")], [], null, 1500, 262144, 131072);
            return new(claim, row, provider, [], [], 0, 0) { ExecutionProfile = profile };
        }

        // Each alias stands for an approved tool of its own connection: the same family, another selection.
        public AiAssistantExecutionContextResponse WithExternalTools(int answerVersion = 1, IReadOnlyList<string>? aliases = null)
        {
            var context = Context();
            var profile = context.ExecutionProfile!;
            var channel = profile.ChannelContext;
            AssistantExternalToolOffer[] offers = [.. (aliases ?? ["external_123"]).Select(alias => new AssistantExternalToolOffer(
                new("external.family", 1), alias, "Read a public catalog", EmptySchema, "catalog.read", "approved-snapshot-" + alias))];
            return context with
            {
                ExecutionProfile = profile with
                {
                    ExternalTools = [.. offers.Select(AiAssistantCapabilityCatalogPolicy.Reserve)],
                    ChannelContext = channel with
                    {
                        AllowedCapabilities = [.. channel.AllowedCapabilities, offers[0].Capability, new("draft.note", 1)],
                        AllowedTerminals = [new("assistant_answer", answerVersion), new("assistant_proposal", 1)],
                        RequiredPermissions = new([.. channel.RequiredPermissions.Actor, offers[0].RequiredPermission], [])
                    }
                },
                ExternalTools = offers,
                ProviderRequest = context.ProviderRequest with
                {
                    Tools = [.. context.ProviderRequest.Tools, .. offers.Select(offer => new LlmToolDefinition(offer.Name, offer.Description, offer.InputSchemaJson)),
                        new("draft.note", "Draft a note", EmptySchema), new("assistant_proposal", "Select a proposal", EmptySchema)]
                }
            };
        }
    }
    private sealed class Queries : IAssistantCapabilitySource, IAssistantCapabilityExecutor
    {
        public int Calls { get; private set; }
        public int ExternalCalls { get; private set; }
        public List<string> ExternalNames { get; } = [];
        public int ProposalCalls { get; private set; }
        public AssistantCapabilityRequest? LastRequest { get; private set; }
        public Action? OnExecute { get; set; }
        public bool WithoutEvidence { get; set; }
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } = [new("users.summary", 1,
            AssistantCapabilityKind.Read, "summary", EmptySchema, SystemQueryCapabilityCodec.OutputSchemaJson,
            new(["users.read"], []), new(4096, 16384, 50, 5)),
            PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true },
            PreparedAssistantCapabilitySource.Definition(AssistantReadProposal.Reference.Id, kind: AssistantCapabilityKind.Proposal),
            PreparedAssistantCapabilitySource.Definition("draft.note", kind: AssistantCapabilityKind.Proposal)];
        public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
        {
            if (request.Capability == AssistantReadProposal.Reference)
            {
                var observed = new SystemQueryEvidence(Guid.NewGuid(), request.Capability.Id, request.Capability.Version,
                    new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc), 1, null, [], [new(null, [new("Item", "GRAIN")])]);
                return Task.FromResult<Result<AssistantCapabilityResponse>>(new AssistantCapabilityResponse("complete",
                    new AssistantReadProposal("private-selection", "read_records", "{}"), [observed], 1));
            }
            if (request.ExternalTool is not null)
            {
                ExternalCalls++;
                ExternalNames.Add(request.ExternalTool.Name);
                Assert.NotNull(request.ExecutionState);
                Assert.Empty(request.ObservedReads);
                var evidence = new SystemQueryEvidence(Guid.NewGuid(), request.Capability.Id, request.Capability.Version,
                    new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc), null, null, [request.ExternalTool.RequiredPermission],
                    [new(null, [new("Catalog", "Available")])]);
                return Task.FromResult<Result<AssistantCapabilityResponse>>(new AssistantCapabilityResponse("complete",
                    new FictionalExternalPayload(evidence.Id, "Public catalog result"), [evidence], 1));
            }
            if (request.Capability.Id == "draft.note")
            {
                ProposalCalls++;
                return Task.FromResult<Result<AssistantCapabilityResponse>>(new AssistantCapabilityResponse("complete",
                    new FictionalAssistantProposalPayload(Guid.NewGuid(), "Proposed note"), [], 1));
            }
            using var arguments = JsonDocument.Parse(request.ArgumentsJson);
            if (arguments.RootElement.ValueKind != JsonValueKind.Object || arguments.RootElement.EnumerateObject().Any())
                return Task.FromResult<Result<AssistantCapabilityResponse>>(AiAssistantErrors.ToolRejected);
            Calls++;
            OnExecute?.Invoke();
            LastRequest = request;
            if (WithoutEvidence) return Task.FromResult<Result<AssistantCapabilityResponse>>(SystemQueryCapabilityCodec.Response("notConnected", null));
            return Task.FromResult<Result<AssistantCapabilityResponse>>(SystemQueryCapabilityCodec.Response("complete", new(Guid.NewGuid(), "users.summary", 1,
                new DateTime(2026, 10, 4, 0, 0, 0, DateTimeKind.Utc), null, "users", ["users.read"], [new(null, [new("Active", "10")])])));
        }
        public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) => capability.Id switch
        {
            "users.summary" => SystemQueryCapabilityCodec.ParseOutput(capability, outputJson, Definitions, "complete", "notConnected"),
            "business.propose-read" => JsonSerializer.Deserialize<AssistantReadProposal>(outputJson, AiAssistantResponsePolicy.JsonOptions)!,
            "external.family" => JsonSerializer.Deserialize<FictionalExternalPayload>(outputJson, AiAssistantResponsePolicy.JsonOptions)!,
            _ => JsonSerializer.Deserialize<FictionalAssistantProposalPayload>(outputJson, AiAssistantResponsePolicy.JsonOptions)!
        };
    }
    private sealed record FictionalExternalPayload(Guid EvidenceId, string Text) : AssistantCapabilityPayload;
    private sealed class Client : ILlmConversationClient
    {
        public int Calls { get; private set; }
        public Func<LlmConversationRequest, CancellationToken, Task<Result<LlmConversationResponse>>>? OnSend { get; set; }
        public Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            return OnSend!(request, cancellationToken);
        }
    }
}
