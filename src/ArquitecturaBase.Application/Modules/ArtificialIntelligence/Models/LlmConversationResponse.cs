using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

public sealed record LlmConversationResponse(string State, IReadOnlyList<LlmToolCall> ToolCalls,
    string? Continuation, LlmConversationUsage? Usage)
{
    public AssistantNormalizedAudio? NormalizedAudio { get; init; }
    public StructuredDocumentReading? DocumentReading { get; init; }
    /// <summary>AB-433: the bytes of the serialized request and of the response body, for the turn's log; null when not measured.</summary>
    public int? RequestBytes { get; init; }
    public int? ResponseBytes { get; init; }
    public override string ToString() => "LlmConversationResponse { content: [REDACTED] }";
}

public sealed record LlmToolCall(string CallId, string Name, string ArgumentsJson)
{
    public override string ToString() => "LlmToolCall { arguments: [REDACTED] }";
}

public sealed record LlmConversationUsage(long? InputTokens, long? OutputTokens)
{
    public long? CachedInputTokens { get; init; }
    public long? CacheWriteTokens { get; init; }
    public decimal? AudioSeconds { get; init; }
}
