using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// ADR 0046: the voluntary check, through the same adapter the engine uses and with fictional data only. Two calls: the model has to call
/// <c>probe_lookup</c> with the given code, and with its simulated result close with <c>probe_answer</c> and the number it read. Nothing of
/// the business, no person and no channel takes part; nothing is repeated, and an uncertain call stops it.
/// </summary>
internal sealed class AiConnectionProbePolicy(ILlmConversationClient client, AiAssistantLimits limits)
{
    internal const string LookupTool = "probe_lookup";
    internal const string AnswerTool = "probe_answer";
    internal const string Code = "ABC-123";
    internal const int Value = 42;

    private const string Instructions = "This is a connectivity check with fictional data. First call probe_lookup with the code you are given. "
        + "When you receive its result, immediately call probe_answer with the integer value in that result. "
        + "Never reply with plain text in either step: every response must be a single tool call (probe_lookup first, then probe_answer).";
    private const string LookupSchema = """{"type":"object","properties":{"code":{"type":"string"}},"required":["code"],"additionalProperties":false}""";
    private const string AnswerSchema = """{"type":"object","properties":{"value":{"type":"integer"}},"required":["value"],"additionalProperties":false}""";

    private static readonly LlmToolDefinition[] Tools =
    [
        new(LookupTool, "Looks up a fictional code and returns a number.", LookupSchema),
        new(AnswerTool, "Gives the final answer: the number that probe_lookup returned.", AnswerSchema),
    ];

    public async Task<AiConnectionProbeOutcome> RunAsync(AiConnectionRow connection, string apiKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var first = await client.SendAsync(Request(connection, apiKey, null, [], LookupTool), cancellationToken);
        if (first.IsFailure) return Failed(first.Error, connectionPassed: IsModelAnswer(first.Error), null);
        var usage = first.Value.Usage;
        var lookup = first.Value.ToolCalls.Count == 1 && first.Value.ToolCalls[0] is { Name: LookupTool } call && Argument(call, "code") is JsonElement
            { ValueKind: JsonValueKind.String } code && code.GetString() == Code ? call : null;
        if (first.Value.State != "tools" || lookup is null || first.Value.Continuation is null)
            return new(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun, FailureOf(first.Value),
                false, usage?.InputTokens, usage?.OutputTokens);

        var result = JsonSerializer.Serialize(new { code = Code, value = Value });
        var second = await client.SendAsync(
            Request(connection, apiKey, first.Value.Continuation, [new(lookup.CallId, LookupTool, result)], AnswerTool), cancellationToken);
        if (second.IsFailure) return Failed(second.Error, connectionPassed: true, usage, toolCallPassed: true);
        var total = Add(usage, second.Value.Usage);
        var answered = second.Value.State == "tools" && second.Value.ToolCalls.Count == 1 && second.Value.ToolCalls[0] is { Name: AnswerTool } answer
            && Argument(answer, "value") is JsonElement { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) && number == Value;
        return new(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, answered ? AiConnectionCheckStep.Passed : AiConnectionCheckStep.Failed,
            answered ? null : FailureOf(second.Value), false, total?.InputTokens, total?.OutputTokens);
    }

    private LlmConversationRequest Request(AiConnectionRow connection, string apiKey, string? continuation, IReadOnlyList<LlmToolResult> results,
        string preferredToolName) =>
        new(connection.Provider, connection.Model, apiKey, Instructions, continuation is null ? [new("user", $"Check code {Code}.")] : [],
            Tools, results, continuation, limits.OutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes)
        {
            Endpoint = connection.Endpoint,
            PreferredToolName = preferredToolName,
        };

    // A failure that only the model's answer can produce (an unexpected shape or tool) shows the provider was reached.
    private static bool IsModelAnswer(Error error) => error == AiAssistantErrors.InvalidOutput || error == AiAssistantErrors.ToolRejected;

    private static AiConnectionProbeOutcome Failed(Error error, bool connectionPassed, LlmConversationUsage? usage, bool toolCallPassed = false)
    {
        var uncertain = error.Code == AiAssistantErrors.ProviderUncertain.Code || error.Code == AiAssistantErrors.Canceled.Code;
        var code = uncertain ? AiAssistantErrors.ProviderUncertain.Code : error.Code;
        return toolCallPassed
            ? new(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Failed, code, uncertain, usage?.InputTokens, usage?.OutputTokens)
            : connectionPassed
                ? new(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun, code, uncertain, usage?.InputTokens, usage?.OutputTokens)
                : new(AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun, AiConnectionCheckStep.NotRun, code, uncertain, usage?.InputTokens, usage?.OutputTokens);
    }

    // A refusal or a cut answer is the model's, not the transport's.
    private static string FailureOf(LlmConversationResponse response) => response.State switch
    {
        "incomplete" => AiAssistantErrors.ProviderIncomplete.Code,
        "refusal" => AiAssistantErrors.ProviderRejected.Code,
        _ => AiAssistantErrors.InvalidOutput.Code,
    };

    private static JsonElement? Argument(LlmToolCall call, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(call.ArgumentsJson, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out var value) ? value.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static LlmConversationUsage? Add(LlmConversationUsage? first, LlmConversationUsage? second) =>
        first is null || second is null ? first ?? second
            : new(first.InputTokens + second.InputTokens, first.OutputTokens + second.OutputTokens);
}
