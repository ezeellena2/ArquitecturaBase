using System.Globalization;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ToolScope = ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiAssistantStepScopePolicy.ToolScope;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantToolStepPolicy(AiAssistantCapabilityCatalogPolicy catalog, AiAssistantStepScopePolicy scopes,
    AiAssistantObservationPolicy observations, AiAssistantLimits limits)
{
    private const string UnavailableToolResult = """{"state":"unavailable"}""";

    // The calls of the step, in the order the model asked for them. The first one that fails ends the turn.
    public async Task<Result<ToolStep>> RunAsync(AiAssistantExecutionContextResponse context, LlmConversationResponse response, bool query,
        ToolScope scope, CancellationToken cancellationToken)
    {
        var profile = context.ExecutionProfile!;
        if (!query && context.ToolCalls + response.ToolCalls.Count > limits.ToolCalls) return AiAssistantErrors.LimitExceeded;
        var evidences = context.Evidences.ToList();
        var observed = context.ObservedTools.ToList();
        var proposals = context.Proposals.ToList();
        var reads = context.ObservedReads.ToList();
        var fresh = context.PreloadedTools.ToList();
        var results = new List<LlmToolResult>();
        var skipped = context.SkippedCallIds.ToList();
        var bytes = context.ToolBytes;
        var culture = CultureInfo.GetCultureInfo(context.Turn.Culture);
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            foreach (var call in response.ToolCalls)
            {
                if (!context.ProviderRequest.Tools.Any(t => t.Name == call.Name)) return AiAssistantErrors.ToolRejected;
                var offer = context.ExternalTools.SingleOrDefault(tool => tool.Name == call.Name);
                var reference = offer?.Capability ?? profile.ChannelContext.AllowedCapabilities.SingleOrDefault(c => c.Id == call.Name);
                var definition = reference is null ? null : catalog.Find(reference);
                if (definition is null || definition.ExternalToolFamily != (offer is not null)) return AiAssistantErrors.ToolRejected;
                if (offer is not null && AiAssistantStepScopePolicy.Rejects(offer, context, profile)) return AiAssistantErrors.ToolRejected;
                var callScope = AiAssistantStepScopePolicy.ScopeOf(definition);
                if (AiAssistantStepScopePolicy.Conflicts(scope, callScope))
                {
                    skipped.Add(call.CallId);
                    results.Add(new(call.CallId, call.Name, UnavailableToolResult));
                    continue;
                }
                if (callScope != ToolScope.Shared) scope = callScope;
                // Ordinals follow every observed tool, the preloads included; ToolCalls counts only the model's calls.
                var outcome = await observations.ObserveAsync(context, profile.ChannelContext, reference!, definition, call.CallId, call.ArgumentsJson,
                    observed.Count + 1, bytes, offer, cancellationToken);
                if (outcome.IsFailure) return outcome.Error;
                var observation = outcome.Value;
                bytes += observation.Tool.Bytes;
                results.Add(observation.Result);
                evidences.AddRange(observation.Evidences);
                fresh.Add(observation.Tool);
                observed.Add(observation.Tool);
                if (observation.Proposal is { } proposal) proposals.Add(proposal);
                else if (observation.Read is { } read) reads.Add(read);
            }
        }
        finally { CultureInfo.CurrentCulture = previousCulture; CultureInfo.CurrentUICulture = previousUiCulture; }
        return new ToolStep(scope, results, skipped, bytes)
            { Evidences = evidences, Observed = observed, Proposals = proposals, Reads = reads, Fresh = fresh };
    }

    public AiAssistantExecutionContextResponse Next(AiAssistantExecutionContextResponse context, LlmConversationResponse response, ToolStep step,
        LlmConversationRequest nextRequest, bool query)
    {
        return context with { ProviderRequest = scopes.WithToolScope(nextRequest, context, step.Scope),
            Claim = query ? context.Claim with { ContinuingPersonalRead = true } : context.Claim,
            Evidences = step.Evidences, ObservedTools = step.Observed, Proposals = step.Proposals, ObservedReads = step.Reads,
            ToolCalls = context.ToolCalls + response.ToolCalls.Count, ToolBytes = step.Bytes, PreloadedTools = [], SkippedCallIds = step.Skipped };
    }

    internal sealed record ToolStep(ToolScope Scope, IReadOnlyList<LlmToolResult> Results, IReadOnlyList<string> Skipped, int Bytes)
    {
        public required IReadOnlyList<SystemQueryEvidence> Evidences { get; init; }
        public required IReadOnlyList<AiAssistantObservedTool> Observed { get; init; }
        public required IReadOnlyList<AssistantObservedProposal> Proposals { get; init; }
        public required IReadOnlyList<AssistantObservedRead> Reads { get; init; }
        public required IReadOnlyList<AiAssistantObservedTool> Fresh { get; init; }
    }
}
