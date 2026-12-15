using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

public sealed record LlmConversationRequest(AiProvider Provider, string Model, string ApiKey, string SystemPrompt,
    IReadOnlyList<LlmConversationMessage> Messages, IReadOnlyList<LlmToolDefinition> Tools,
    IReadOnlyList<LlmToolResult> ToolResults, string? Continuation, int MaxOutputTokens,
    int MaxResponseBytes, int MaxContinuationBytes)
{
    /// <summary>ADR 0046: the saved connection's region or URL, the one its key belongs to; null for a fixed destination.</summary>
    public string? Endpoint { get; init; }
    /// <summary>AB-330: when set, asks native provider protocols to require this tool from <see cref="Tools"/>; Chat Completions omits <c>tool_choice</c>.</summary>
    public string? PreferredToolName { get; init; }
    public AssistantAudioInput? Audio { get; init; }
    public int AudioMaximumBytes { get; init; }
    /// <summary>ReadDocument: the private document, the bytes its sealed profile takes and whether it asks for a low reasoning effort.</summary>
    public AssistantDocumentInput? Document { get; init; }
    public int DocumentMaximumBytes { get; init; }
    public bool LowReasoningEffort { get; init; }
    public override string ToString() => "LlmConversationRequest { content and credential: [REDACTED] }";
}

public sealed record LlmConversationMessage(string Role, string Text)
{
    public override string ToString() => "LlmConversationMessage { content: [REDACTED] }";
}

public sealed record LlmToolDefinition(string Name, string Description, string ParametersJson)
{
    /// <summary>The owner validates arguments against the approved schema, which can contain optional parameters.</summary>
    [JsonIgnore]
    public bool ValidatedByOwner { get; init; }
}
public sealed record LlmToolResult(string CallId, string Name, string ResultJson)
{
    public override string ToString() => "LlmToolResult { content: [REDACTED] }";
}
