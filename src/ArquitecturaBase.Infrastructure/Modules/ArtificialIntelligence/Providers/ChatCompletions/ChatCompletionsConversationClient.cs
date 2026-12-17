using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;

/// <summary>
/// ADR 0046: DeepSeek, Model Studio and a compatible service, by Chat Completions (<c>POST {base}/chat/completions</c>, Bearer key). Sharing
/// the format does not prove the same behavior: no <c>tool_choice</c> or <c>parallel_tool_calls</c> is sent (DeepSeek rejects a forced
/// choice in thinking mode, Model Studio does not document them), and the assistant message goes back with its <c>reasoning_content</c>,
/// which DeepSeek needs in a tool loop. A compatible service's URL is reached only through <see cref="PublicDestinationHandler"/>.
/// </summary>
internal sealed class ChatCompletionsConversationClient(IHttpClientFactory factory, LlmConversationHttpTransport transport) : ILlmConversationClient
{
    internal const string FixedHttpClientName = "AiAssistantChatCompletions";
    internal const string CustomHttpClientName = "AiAssistantChatCompletionsCustom";

    public async Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
    {
        if (AiProviderDestinations.ChatCompletionsBase(request.Provider, request.Endpoint) is not { } baseUri) return AiAssistantErrors.Invalid;
        try
        {
            var names = LlmConversationHttpTransport.ToolNames(request);
            var items = transport.ReadItems(request, request.Provider);
            AppendToolResults(items, request.ToolResults);
            var messages = new List<JsonElement> { JsonSerializer.SerializeToElement(new { role = "system", content = request.SystemPrompt }) };
            messages.AddRange(items);
            var tools = request.Tools.Select(tool => new
            {
                type = "function",
                function = new { name = LlmConversationHttpTransport.ProviderToolName(tool.Name), description = tool.Description,
                    parameters = LlmConversationHttpTransport.ParseObject(tool.ParametersJson) },
            }).ToArray();
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "chat/completions"));
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
            message.Content = JsonContent.Create(new { model = request.Model, messages, tools, max_tokens = request.MaxOutputTokens, stream = false });
            var client = factory.CreateClient(AiProviderDestinations.IsCustom(request.Provider) ? CustomHttpClientName : FixedHttpClientName);
            return await transport.SendAsync(client, message, request, root => Parse(root, request.Provider, items, names, request.MaxContinuationBytes), cancellationToken);
        }
        catch (JsonException) { return AiAssistantErrors.Invalid; }
    }

    private static void AppendToolResults(List<JsonElement> items, IReadOnlyList<LlmToolResult> results)
    {
        var pending = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var role = LlmConversationHttpTransport.Text(item, "role");
            if (role == "assistant" && item.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
                foreach (var call in calls.EnumerateArray())
                {
                    var function = call.TryGetProperty("function", out var value) ? value : default;
                    if (!pending.TryAdd(LlmConversationHttpTransport.RequiredText(call, "id"), LlmConversationHttpTransport.RequiredText(function, "name")))
                        throw new JsonException("Invalid prior tool call.");
                }
            else if (role == "tool" && !pending.Remove(LlmConversationHttpTransport.RequiredText(item, "tool_call_id")))
                throw new JsonException("Invalid prior tool result.");
        }
        if (pending.Count != results.Count) throw new JsonException("Tool results must answer every pending call exactly once.");
        foreach (var result in results)
        {
            if (!pending.Remove(result.CallId, out var name) || name != LlmConversationHttpTransport.ProviderToolName(result.Name))
                throw new JsonException("Tool result does not match its call.");
            _ = LlmConversationHttpTransport.ParseObject(result.ResultJson);
            items.Add(JsonSerializer.SerializeToElement(new { role = "tool", tool_call_id = result.CallId, content = result.ResultJson }));
        }
    }

    private Result<LlmConversationResponse> Parse(JsonElement root, AiProvider provider, List<JsonElement> items, Dictionary<string, string> names,
        int continuationBytes)
    {
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
            return AiAssistantErrors.InvalidOutput;
        var choice = choices[0];
        var usage = Usage(root);
        var finish = LlmConversationHttpTransport.Text(choice, "finish_reason");
        if (finish == "length") return new LlmConversationResponse("incomplete", [], null, usage);
        if (finish == "content_filter") return new LlmConversationResponse("refusal", [], null, usage);
        if (!choice.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return AiAssistantErrors.InvalidOutput;
        if (LlmConversationHttpTransport.Text(message, "refusal") is { Length: > 0 }) return new LlmConversationResponse("refusal", [], null, usage);
        if (finish is not (null or "stop" or "tool_calls")) return new LlmConversationResponse("incomplete", [], null, usage);
        if (!message.TryGetProperty("tool_calls", out var toolCalls) || toolCalls.ValueKind != JsonValueKind.Array) return AiAssistantErrors.InvalidOutput;
        var ids = items.Where(item => LlmConversationHttpTransport.Text(item, "role") == "assistant" && item.TryGetProperty("tool_calls", out var prior)
                && prior.ValueKind == JsonValueKind.Array)
            .SelectMany(item => item.GetProperty("tool_calls").EnumerateArray().Select(call => LlmConversationHttpTransport.RequiredText(call, "id")))
            .ToHashSet(StringComparer.Ordinal);
        var calls = new List<LlmToolCall>();
        foreach (var call in toolCalls.EnumerateArray())
        {
            if (LlmConversationHttpTransport.Text(call, "type") is not (null or "function") || !call.TryGetProperty("function", out var function)
                || function.ValueKind != JsonValueKind.Object) return AiAssistantErrors.InvalidOutput;
            var callId = LlmConversationHttpTransport.RequiredText(call, "id");
            var name = LlmConversationHttpTransport.RequiredText(function, "name");
            if (!names.TryGetValue(name, out var original)) return AiAssistantErrors.ToolRejected;
            if (!ids.Add(callId) || callId.Length > 128 || calls.Count >= transport.MaximumToolCalls) return AiAssistantErrors.InvalidOutput;
            var arguments = LlmConversationHttpTransport.RequiredText(function, "arguments");
            _ = LlmConversationHttpTransport.ParseObject(arguments);
            calls.Add(new(callId, original, arguments));
        }
        if (calls.Count == 0) return AiAssistantErrors.InvalidOutput;
        // The assistant message as the protocol takes it back: its text, its calls and, when the provider gives one, its reasoning.
        var assistant = new JsonObject { ["role"] = "assistant", ["content"] = message.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.String ? content.GetString() : null };
        if (message.TryGetProperty("reasoning_content", out var reasoning) && reasoning.ValueKind == JsonValueKind.String)
            assistant["reasoning_content"] = reasoning.GetString();
        assistant["tool_calls"] = JsonNode.Parse(toolCalls.GetRawText());
        items.Add(JsonSerializer.SerializeToElement(assistant));
        var continuation = transport.Continuation(provider, items, continuationBytes);
        if (continuation.IsFailure) return continuation.Error;
        return new LlmConversationResponse("tools", calls, continuation.Value, usage);
    }

    internal static LlmConversationUsage? Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind == JsonValueKind.Null) return null;
        if (usage.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid usage.");
        var input = Tokens(usage, "prompt_tokens");
        var output = Tokens(usage, "completion_tokens");
        long? cached = null;
        long? cacheWrite = null;
        if (usage.TryGetProperty("prompt_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            cached = Tokens(details, "cached_tokens");
            cacheWrite = Tokens(details, "cache_write_tokens");
        }
        cached ??= Tokens(usage, "prompt_cache_hit_tokens");
        if (cached is not null && input is not null && cached.Value > input.Value) cached = input.Value;
        return input is null && output is null ? null : new(input, output)
        {
            CachedInputTokens = cached,
            CacheWriteTokens = cacheWrite,
        };
    }

    private static long? Tokens(JsonElement usage, string name)
    {
        if (!usage.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var tokens) || tokens < 0) throw new JsonException("Invalid token count.");
        return tokens;
    }
}
