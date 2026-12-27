using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

// AB-352: what the owner gives back is not used when it is late, unknown, someone else's, rejected or too long.
public sealed partial class AiAssistantObservedReadTests
{
    [Fact]
    public async Task A_turn_that_expires_before_reading_never_asks_the_owner()
    {
        var scenario = Scenario();
        var context = scenario.Context();
        scenario.Clock.Advance(TimeSpan.FromSeconds(new AiAssistantLimits().RunningSeconds));

        var result = await scenario.Execution.AdvanceAsync(context, ReadCall(), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.Expired, result.Error);
        Assert.Equal(0, scenario.Source.ReadExecutions);
        Assert.Empty(scenario.Store.Tools);
        Assert.Equal(0, scenario.Work.Commits);
    }

    [Theory]
    [InlineData("output")]
    [InlineData("anotherSource")]
    [InlineData("anotherPermission")]
    public async Task An_output_or_evidence_the_owner_does_not_recognize_is_rejected(string variant)
    {
        var scenario = Scenario();
        if (variant == "output") scenario.Source.CurrentRevision = 0;
        else scenario.Source.ReadEvidences = [new SystemQueryEvidence(Guid.NewGuid(), variant == "anotherSource" ? "fixture.another" : ObservedReadAssistantSource.ReadId, 1,
            scenario.Clock.GetUtcNow().UtcDateTime, null, null, variant == "anotherPermission" ? ["fixture.another.read"] : [], [])];

        var result = await scenario.Execution.AdvanceAsync(scenario.Context(), ReadCall(), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.InvalidOutput, result.Error);
        Assert.Equal(1, scenario.Source.ReadExecutions);
        Assert.Empty(scenario.Store.Tools);
        Assert.Equal(0, scenario.Work.Commits);
    }

    [Fact]
    public async Task A_rejected_proposal_is_shown_to_the_model_and_cannot_be_chosen()
    {
        var scenario = Scenario();
        var definition = PreparedAssistantCapabilitySource.Definition("fictional.proposal", kind: AssistantCapabilityKind.Proposal);
        var rejection = new FictionalAssistantProposalPayload(Guid.NewGuid(), "The name is missing");
        var source = new PreparedAssistantCapabilitySource([definition]) { Rejection = rejection };
        var execution = new AiAssistantExecutionService(null!, scenario.Guard, new([source], scenario.Permissions), source, null!, new(), scenario.Clock,
            NullLogger<AiAssistantExecutionService>.Instance);
        var context = scenario.Context();
        context = context with
        {
            ExecutionProfile = scenario.Profile with { ChannelContext = scenario.Profile.ChannelContext with { AllowedCapabilities = [new(definition.Id, 1)] } },
            ProviderRequest = context.ProviderRequest with { Tools = [new(definition.Id, "proposal", "{}"), new("assistant_proposal", "close", "{}")] }
        };

        var proposed = await execution.AdvanceAsync(context, new("tools", [new("proposal-call", definition.Id, "{}")], null, null), Ct);

        Assert.True(proposed.IsSuccess);
        var shown = Assert.Single(proposed.Value.Context.ProviderRequest.ToolResults);
        Assert.Equal(JsonSerializer.Serialize(new { state = "rejected", payload = rejection }, AiAssistantResponsePolicy.JsonOptions), shown.ResultJson);
        var tool = Assert.Single(proposed.Value.NewTools);
        Assert.Equal(("rejected", null), (tool.State, tool.ProposalId));
        Assert.Empty(proposed.Value.Context.Proposals);

        // The only identifier the model saw is the owner's, inside the reasons.
        var chosen = await execution.AdvanceAsync(proposed.Value.Context,
            new("tools", [new("select-call", "assistant_proposal", JsonSerializer.Serialize(new { proposalId = rejection.DefinitionId }))], null, null), Ct);

        Assert.True(chosen.IsFailure);
        Assert.Equal(AiAssistantErrors.InvalidOutput, chosen.Error);
        Assert.Equal(1, source.Calls);
        Assert.Empty(scenario.Store.Tools);
        Assert.Equal(0, scenario.Work.Commits);
    }

    // Each read fits its own limit; the fifth, in another step, passes the turn's.
    [Fact]
    public async Task The_text_read_in_the_whole_turn_has_one_limit()
    {
        var limits = new AiAssistantLimits();
        var scenario = Scenario();
        scenario.Source.CurrentName = new string('x', 15_000);
        Assert.True((await scenario.Dispatch.BeginProviderStepAsync(scenario.Claim, Ct)).Value);
        var first = await scenario.Execution.AdvanceAsync(scenario.Context(), new("tools",
            [.. Enumerable.Range(1, 4).Select(number => new LlmToolCall("read-" + number, ObservedReadAssistantSource.ReadId, "{}"))], null, null), Ct);
        Assert.True(first.IsSuccess);
        Assert.True((await scenario.Dispatch.RecordProgressAsync(scenario.Claim, first.Value, Ct)).IsSuccess);
        var read = first.Value.NewTools[0].Bytes;
        Assert.True(read <= limits.ToolResultBytes && read * 4 <= limits.ToolAggregateBytes && read * 5 > limits.ToolAggregateBytes);

        var fifth = await scenario.Execution.AdvanceAsync(first.Value.Context, ReadCall(), Ct);

        Assert.True(fifth.IsFailure);
        Assert.Equal(AiAssistantErrors.LimitExceeded, fifth.Error);
        Assert.Equal(5, scenario.Source.ReadExecutions);
        Assert.Equal(4, scenario.Store.Tools.Count);
        Assert.Equal((4, read * 4), (scenario.Store.Turn.ToolCalls, scenario.Store.Turn.ToolBytes));
    }
}
