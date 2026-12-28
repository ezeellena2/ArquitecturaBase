using System.Text;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// Whether the model's answer has a shape the turn can use: actions, each with its own identifier, and a continuation that fits.
internal static class AiAssistantStepShapePolicy
{
    public static Result Validate(AiAssistantExecutionContextResponse context, LlmConversationResponse response, AiAssistantLimits limits)
    {
        if (response.NormalizedAudio is not null || response.DocumentReading is not null) return AiAssistantErrors.InvalidOutput;
        if (response.State == "incomplete") return AiAssistantErrors.ProviderIncomplete;
        if (response.State == "refusal") return AiAssistantErrors.ProviderRejected;
        if (response.State != "tools" || response.ToolCalls.Count == 0) return AiAssistantErrors.InvalidOutput;
        if (response.Continuation is { } continuation && Encoding.UTF8.GetByteCount(continuation) is var continuationBytes
            && continuationBytes > limits.ContinuationBytes)
            return AiAssistantErrors.LimitExceededBy(nameof(AiAssistantLimits.ContinuationBytes), continuationBytes, limits.ContinuationBytes);
        var uniqueIds = response.ToolCalls.Select(t => t.CallId).ToHashSet(StringComparer.Ordinal);
        if (uniqueIds.Count != response.ToolCalls.Count || response.ToolCalls.Any(t => string.IsNullOrWhiteSpace(t.CallId) || t.CallId.Length > 200 ||
            context.ObservedTools.Any(p => p.CallId == t.CallId) || context.SkippedCallIds.Contains(t.CallId, StringComparer.Ordinal)))
            return AiAssistantErrors.InvalidOutput;
        return Result.Success();
    }
}
