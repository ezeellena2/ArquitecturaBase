using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ToolScope = ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiAssistantStepScopePolicy.ToolScope;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// How a turn ends: with an answer or with proposals it observed, by the terminal its entrance sealed.
internal static class AiAssistantClosingPolicy
{
    public static LlmToolCall[] Terminals(LlmConversationResponse response) =>
        response.ToolCalls.Where(t => t.Name is "assistant_answer" or "assistant_proposal").ToArray();

    public static Result<AiAssistantAdvanceResponse> Close(AiAssistantExecutionContextResponse context, LlmConversationResponse response,
        LlmToolCall[] terminals, ToolScope scope)
    {
        var profile = context.ExecutionProfile!;
        if (terminals.Length != 1 || response.ToolCalls.Count != 1 ||
            !context.ProviderRequest.Tools.Any(t => t.Name == terminals[0].Name)) return AiAssistantErrors.InvalidOutput;
        // A terminal can close the first step: the preloads are recorded with it.
        if (terminals[0].Name == "assistant_proposal") return CloseWithProposals(context, response, profile, terminals, scope);
        if (profile.ChannelContext.AllowedTerminals.Contains(new AssistantTerminalReference("assistant_answer", 2)))
            return CloseWithAnswerOrProposal(context, response, profile, terminals, scope);
        if (!profile.ChannelContext.AllowedTerminals.Contains(new AssistantTerminalReference("assistant_answer", 1))) return AiAssistantErrors.InvalidOutput;
        var answer = ParseAnswer(terminals[0].ArgumentsJson);
        if (answer.IsFailure) return answer.Error;
        var verified = AiAssistantEvidenceVerifier.Verify(answer.Value, context.Evidences);
        return verified.IsFailure ? verified.Error : new AiAssistantAdvanceResponse(context, answer.Value, context.PreloadedTools, response.Usage);
    }

    private static Result<AiAssistantAdvanceResponse> CloseWithProposals(AiAssistantExecutionContextResponse context, LlmConversationResponse response,
        AiAssistantExecutionProfileSnapshot profile, LlmToolCall[] terminals, ToolScope scope)
    {
        if (scope == ToolScope.External) return AiAssistantErrors.ToolRejected;
        if (profile.ChannelContext.AllowedTerminals.Contains(new AssistantTerminalReference("assistant_proposal", 2)))
        {
            var selection = AiAssistantTerminalPolicy.ValidateProposals(profile.ChannelContext, context.Claim.TurnId,
                terminals[0].Name, terminals[0].ArgumentsJson, context.Proposals);
            return selection.IsFailure ? selection.Error : new AiAssistantAdvanceResponse(context, null, context.PreloadedTools, response.Usage)
                { Proposal = selection.Value[0], Proposals = selection.Value };
        }
        var proposal = AiAssistantTerminalPolicy.ValidateProposal(profile.ChannelContext, context.Claim.TurnId,
            terminals[0].Name, terminals[0].ArgumentsJson, context.Proposals);
        return proposal.IsFailure ? proposal.Error : new AiAssistantAdvanceResponse(context, null, context.PreloadedTools, response.Usage) { Proposal = proposal.Value };
    }

    private static Result<AiAssistantAdvanceResponse> CloseWithAnswerOrProposal(AiAssistantExecutionContextResponse context, LlmConversationResponse response,
        AiAssistantExecutionProfileSnapshot profile, LlmToolCall[] terminals, ToolScope scope)
    {
        var closing = ParseAnswerWithProposal(terminals[0].ArgumentsJson);
        if (closing.IsFailure) return closing.Error;
        AssistantObservedProposal? selected = null;
        if (closing.Value.ProposalId is { } proposalId)
        {
            if (scope == ToolScope.External) return AiAssistantErrors.ToolRejected;
            var proposal = AiAssistantTerminalPolicy.SelectObserved(profile.ChannelContext, context.Claim.TurnId, proposalId, context.Proposals);
            if (proposal.IsFailure) return proposal.Error;
            selected = proposal.Value;
        }
        var checkedAnswer = AiAssistantEvidenceVerifier.Verify(closing.Value.Answer, context.Evidences, selected is not null);
        return checkedAnswer.IsFailure ? checkedAnswer.Error
            : new AiAssistantAdvanceResponse(context, closing.Value.Answer, context.PreloadedTools, response.Usage) { Proposal = selected };
    }

    private static Result<AiAssistantAnswer> ParseAnswer(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            if (!StrictObject(json.RootElement, ["kind", "text", "evidenceIds"], 3)) return AiAssistantErrors.InvalidOutput;
            var root = json.RootElement;
            if (root.GetProperty("kind").ValueKind != JsonValueKind.String || root.GetProperty("text").ValueKind != JsonValueKind.String ||
                root.GetProperty("evidenceIds").ValueKind != JsonValueKind.Array) return AiAssistantErrors.InvalidOutput;
            var ids = new List<Guid>();
            foreach (var id in root.GetProperty("evidenceIds").EnumerateArray())
                if (id.ValueKind != JsonValueKind.String || !Guid.TryParse(id.GetString(), out var value)) return AiAssistantErrors.InvalidOutput;
                else ids.Add(value);
            return new AiAssistantAnswer(root.GetProperty("kind").GetString()!, root.GetProperty("text").GetString()!, ids);
        }
        catch (JsonException) { return AiAssistantErrors.InvalidOutput; }
    }

    // assistant_answer@2: proposalId names the proposal of this turn when kind is proposal, and is null otherwise.
    private static Result<(AiAssistantAnswer Answer, Guid? ProposalId)> ParseAnswerWithProposal(string arguments)
    {
        try
        {
            using var json = JsonDocument.Parse(arguments);
            var root = json.RootElement;
            if (!StrictObject(root, ["kind", "text", "evidenceIds", "proposalId"], 4)) return AiAssistantErrors.InvalidOutput;
            var proposal = root.GetProperty("proposalId");
            Guid? proposalId = proposal.ValueKind == JsonValueKind.Null ? null
                : proposal.ValueKind == JsonValueKind.String && Guid.TryParse(proposal.GetString(), out var id) ? id : Guid.Empty;
            if (proposalId == Guid.Empty) return AiAssistantErrors.InvalidOutput;
            var answer = ParseAnswer(JsonSerializer.Serialize(new { kind = root.GetProperty("kind"), text = root.GetProperty("text"),
                evidenceIds = root.GetProperty("evidenceIds") }, AiAssistantResponsePolicy.JsonOptions));
            if (answer.IsFailure) return answer.Error;
            return answer.Value.Kind == "proposal" == proposalId.HasValue ? (answer.Value, proposalId) : AiAssistantErrors.InvalidOutput;
        }
        catch (JsonException) { return AiAssistantErrors.InvalidOutput; }
    }

    public static bool StrictObject(JsonElement element, string[] allowed, int? expectedCount)
    {
        if (element.ValueKind != JsonValueKind.Object) return false;
        var properties = element.EnumerateObject().Select(p => p.Name).ToArray();
        return properties.Distinct(StringComparer.Ordinal).Count() == properties.Length &&
            (expectedCount is null || properties.Length == expectedCount) && properties.All(p => allowed.Contains(p, StringComparer.Ordinal));
    }
}
