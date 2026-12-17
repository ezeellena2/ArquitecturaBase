using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Gemini;

/// <summary>
/// ADR 0046: the Gemini API by its own protocol (<c>POST v1beta/models/{model}:generateContent</c>, <c>x-goog-api-key</c>), not its OpenAI
/// layer. Tools go as <c>functionDeclarations</c> with <c>parametersJsonSchema</c>; the model's content goes back verbatim, with its
/// <c>thoughtSignature</c>, as Gemini asks for function calling, and each <c>functionResponse</c> carries the id of its call when the model
/// gave one. A call without an id gets a deterministic one from its position, never sent back to Gemini.
/// </summary>
internal sealed class GeminiConversationClient(HttpClient client, LlmConversationHttpTransport transport) : ILlmConversationClient
{
    private static readonly HashSet<string> Refusals = new(StringComparer.Ordinal)
        { "SAFETY", "RECITATION", "LANGUAGE", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII", "IMAGE_SAFETY" };
    private static readonly HashSet<string> PartFields = new(StringComparer.Ordinal) { "text", "thought", "thoughtSignature", "functionCall" };

    public async Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
    {
        if (request.Provider != AiProvider.Gemini || request.Endpoint is not null) return AiAssistantErrors.Invalid;
        try
        {
            var names = LlmConversationHttpTransport.ToolNames(request);
            var contents = request.Continuation is null ? FirstContents(request) : transport.ReadItems(request, AiProvider.Gemini);
            AppendToolResults(contents, request.ToolResults);
            var declarations = request.Tools.Select(tool => new
            {
                name = LlmConversationHttpTransport.ProviderToolName(tool.Name), description = tool.Description,
                parametersJsonSchema = LlmConversationHttpTransport.ParseObject(tool.ParametersJson),
            }).ToArray();
            var model = AiModelIdentifier.Normalize(AiProvider.Gemini, request.Model);
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(AiProviderDestinations.Gemini, $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent"));
            message.Headers.Add("x-goog-api-key", request.ApiKey);
            message.Content = request.PreferredToolName is { } preferred
                ? JsonContent.Create(new
                {
                    systemInstruction = new { parts = new[] { new { text = request.SystemPrompt } } }, contents,
                    tools = new[] { new { functionDeclarations = declarations } },
                    toolConfig = new
                    {
                        functionCallingConfig = new
                        {
                            mode = "ANY",
                            allowedFunctionNames = new[] { LlmConversationHttpTransport.PreferredToolName(names, preferred) },
                        },
                    },
                    generationConfig = new { maxOutputTokens = request.MaxOutputTokens },
                })
                : JsonContent.Create(new
                {
                    systemInstruction = new { parts = new[] { new { text = request.SystemPrompt } } }, contents,
                    tools = new[] { new { functionDeclarations = declarations } },
                    generationConfig = new { maxOutputTokens = request.MaxOutputTokens },
                });
            return await transport.SendAsync(client, message, request, root => Parse(root, contents, names, request.MaxContinuationBytes), cancellationToken);
        }
        catch (JsonException) { return AiAssistantErrors.Invalid; }
    }

    private static List<JsonElement> FirstContents(LlmConversationRequest request)
    {
        if (request.ToolResults.Count != 0) throw new JsonException("Tool results require a continuation.");
        return request.Messages.Select(message => message.Role switch
        {
            "user" => JsonSerializer.SerializeToElement(new { role = "user", parts = new[] { new { text = message.Text } } }),
            "assistant" => JsonSerializer.SerializeToElement(new { role = "model", parts = new[] { new { text = message.Text } } }),
            _ => throw new JsonException("Unsupported conversation role."),
        }).ToList();
    }

    // The calls of the last model content, with the id Gemini gave or the one their position gives.
    private static List<(string Id, string Name, string? ProviderId)> PendingCalls(List<JsonElement> contents)
    {
        var calls = new List<(string, string, string?)>();
        if (contents.Count == 0 || LlmConversationHttpTransport.Text(contents[^1], "role") != "model") return calls;
        var parts = contents[^1].GetProperty("parts");
        var index = 0;
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("functionCall", out var call))
                calls.Add((CallId(call, contents.Count - 1, index), LlmConversationHttpTransport.RequiredText(call, "name"), LlmConversationHttpTransport.Text(call, "id")));
            index++;
        }
        return calls;
    }

    private static string CallId(JsonElement call, int content, int part) =>
        LlmConversationHttpTransport.Text(call, "id") is { Length: > 0 } id ? id : string.Create(CultureInfo.InvariantCulture, $"gemini-{content}-{part}");

    private static void AppendToolResults(List<JsonElement> contents, IReadOnlyList<LlmToolResult> results)
    {
        if (contents.Count == 0) throw new JsonException("A conversation needs a user message.");
        var pending = PendingCalls(contents).ToDictionary(call => call.Id, StringComparer.Ordinal);
        if (pending.Count != results.Count) throw new JsonException("Tool results must immediately answer every pending call exactly once.");
        if (results.Count == 0) return;
        var parts = new List<object>();
        foreach (var result in results)
        {
            if (!pending.Remove(result.CallId, out var call) || call.Name != LlmConversationHttpTransport.ProviderToolName(result.Name))
                throw new JsonException("Tool result does not match its call.");
            var response = LlmConversationHttpTransport.ParseObject(result.ResultJson);
            parts.Add(call.ProviderId is { } id
                ? new { functionResponse = (object)new { id, name = call.Name, response } }
                : new { functionResponse = (object)new { name = call.Name, response } });
        }
        contents.Add(JsonSerializer.SerializeToElement(new { role = "user", parts }));
    }

    private Result<LlmConversationResponse> Parse(JsonElement root, List<JsonElement> contents, Dictionary<string, string> names, int continuationBytes)
    {
        var usage = Usage(root);
        if (root.TryGetProperty("promptFeedback", out var feedback) && LlmConversationHttpTransport.Text(feedback, "blockReason") is { Length: > 0 })
            return new LlmConversationResponse("refusal", [], null, usage);
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() != 1)
            return AiAssistantErrors.InvalidOutput;
        var candidate = candidates[0];
        var finish = LlmConversationHttpTransport.Text(candidate, "finishReason");
        if (finish == "MAX_TOKENS") return new LlmConversationResponse("incomplete", [], null, usage);
        if (finish is not null && Refusals.Contains(finish)) return new LlmConversationResponse("refusal", [], null, usage);
        if (finish is not (null or "STOP")) return AiAssistantErrors.InvalidOutput;
        if (!candidate.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array) return AiAssistantErrors.InvalidOutput;
        var ids = contents.Select((item, index) => (item, index)).Where(x => LlmConversationHttpTransport.Text(x.item, "role") == "model")
            .SelectMany(x => x.item.GetProperty("parts").EnumerateArray().Select((part, partIndex) => (part, partIndex))
                .Where(p => p.part.TryGetProperty("functionCall", out _)).Select(p => CallId(p.part.GetProperty("functionCall"), x.index, p.partIndex)))
            .ToHashSet(StringComparer.Ordinal);
        var calls = new List<LlmToolCall>();
        var position = 0;
        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object || part.EnumerateObject().Any(property => !PartFields.Contains(property.Name)))
                return AiAssistantErrors.InvalidOutput;
            if (part.TryGetProperty("functionCall", out var call))
            {
                var name = LlmConversationHttpTransport.RequiredText(call, "name");
                if (!names.TryGetValue(name, out var original)) return AiAssistantErrors.ToolRejected;
                var callId = CallId(call, contents.Count, position);
                if (!ids.Add(callId) || callId.Length > 128 || calls.Count >= transport.MaximumToolCalls) return AiAssistantErrors.InvalidOutput;
                var arguments = call.TryGetProperty("args", out var args) ? args : default;
                if (arguments.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined)) return AiAssistantErrors.InvalidOutput;
                calls.Add(new(callId, original, arguments.ValueKind == JsonValueKind.Object ? arguments.GetRawText() : "{}"));
            }
            position++;
        }
        if (calls.Count == 0) return AiAssistantErrors.InvalidOutput;
        // Gemini asks for its content back as it came, thought signatures included.
        contents.Add(JsonSerializer.SerializeToElement(new { role = "model", parts }));
        var continuation = transport.Continuation(AiProvider.Gemini, contents, continuationBytes);
        if (continuation.IsFailure) return continuation.Error;
        return new LlmConversationResponse("tools", calls, continuation.Value, usage);
    }

    private static LlmConversationUsage? Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage) || usage.ValueKind != JsonValueKind.Object) return null;
        var input = Tokens(usage, "promptTokenCount");
        var cached = Tokens(usage, "cachedContentTokenCount");
        if (cached is not null && input is not null && cached.Value > input.Value) cached = input.Value;
        var candidates = Tokens(usage, "candidatesTokenCount");
        var thoughts = Tokens(usage, "thoughtsTokenCount");
        long? output = candidates is null && thoughts is null ? null : (candidates ?? 0) + (thoughts ?? 0);
        return input is null && output is null ? null : new(input, output) { CachedInputTokens = cached };
    }

    private static long? Tokens(JsonElement usage, string name) =>
        usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var tokens) && tokens >= 0 ? tokens : null;
}
