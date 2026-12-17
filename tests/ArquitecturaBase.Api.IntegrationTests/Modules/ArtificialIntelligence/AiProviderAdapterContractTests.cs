using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Gemini;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

// ADR 0046: the protocols of Gemini (generateContent) and of the Chat Completions providers (DeepSeek, Model Studio and a compatible
// service), with fictional HTTP. They fix what each adapter sends and how it reads what comes back; only the real APIs, with fictional data,
// show that a provider works (docs/guides/configurar-ia.md).
public sealed class AiProviderAdapterContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly AiAssistantLimits Limits = new();

    private static LlmConversationRequest Request(AiProvider provider, string model, string? endpoint = null) =>
        new(provider, model, "fictional-key", "Fictional instructions.", [new("user", "Fictional question")],
            [new("probe.lookup", "Looks up a fictional code.", """{"type":"object","properties":{"code":{"type":"string"}},"required":["code"],"additionalProperties":false}"""),
                new("probe_answer", "Answers.", """{"type":"object","properties":{"value":{"type":"integer"}},"required":["value"],"additionalProperties":false}""")],
            [], null, 256, 65536, 65536) { Endpoint = endpoint };

    private static LlmConversationHttpTransport Transport() => new(Limits, TimeProvider.System);

    [Theory]
    [InlineData(AiProvider.DeepSeek, null, "https://api.deepseek.com/chat/completions")]
    [InlineData(AiProvider.OpenRouter, null, "https://openrouter.ai/api/v1/chat/completions")]
    [InlineData(AiProvider.AlibabaModelStudio, "cn-hongkong", "https://cn-hongkong.dashscope.aliyuncs.com/compatible-mode/v1/chat/completions")]
    [InlineData(AiProvider.AlibabaModelStudio, "ap-southeast-1", "https://dashscope-intl.aliyuncs.com/compatible-mode/v1/chat/completions")]
    [InlineData(AiProvider.OpenAICompatible, "https://llm.example.com/v1", "https://llm.example.com/v1/chat/completions")]
    public async Task Chat_completions_go_to_the_destination_of_the_connection_with_a_bearer_key_outside_the_body(AiProvider provider, string? endpoint, string url)
    {
        var handler = new Recorder(ChatToolCall("call-1", "probe_lookup", """{\"code\":\"ABC\"}""", reasoning: "fictional reasoning"));
        var client = new ChatCompletionsConversationClient(new Factory(handler), Transport());

        var result = await client.SendAsync(Request(provider, "fictional-model", endpoint), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal(url, sent.Url);
        Assert.Equal("Bearer fictional-key", sent.Authorization);
        Assert.Equal(provider == AiProvider.OpenAICompatible ? ChatCompletionsConversationClient.CustomHttpClientName : ChatCompletionsConversationClient.FixedHttpClientName,
            handler.ClientName);
        Assert.DoesNotContain("fictional-key", sent.Body, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("system", body.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal("probe_lookup", body.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.False(body.RootElement.TryGetProperty("tool_choice", out _));
        Assert.Equal(256, body.RootElement.GetProperty("max_tokens").GetInt32());
        var call = Assert.Single(result.Value.ToolCalls);
        Assert.Equal(("call-1", "probe.lookup"), (call.CallId, call.Name));
        Assert.Equal((12L, 3L), (result.Value.Usage!.InputTokens!.Value, result.Value.Usage.OutputTokens!.Value));
    }

    [Fact]
    public async Task Chat_completions_omit_tool_choice_even_when_a_preferred_tool_is_requested()
    {
        var handler = new Recorder(ChatToolCall("call-1", "probe_lookup", """{\"code\":\"ABC\"}"""));
        var client = new ChatCompletionsConversationClient(new Factory(handler), Transport());

        var result = await client.SendAsync(Request(AiProvider.DeepSeek, "deepseek-reasoner") with { PreferredToolName = "probe.lookup" }, Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.False(body.RootElement.TryGetProperty("tool_choice", out _));
    }

    [Fact]
    public async Task The_tool_result_goes_back_with_the_assistant_message_and_its_reasoning()
    {
        var handler = new Recorder(ChatToolCall("call-1", "probe_lookup", """{\"code\":\"ABC\"}""", reasoning: "fictional reasoning"),
            ChatToolCall("call-2", "probe_answer", """{\"value\":42}"""));
        var client = new ChatCompletionsConversationClient(new Factory(handler), Transport());
        var first = await client.SendAsync(Request(AiProvider.DeepSeek, "deepseek-flash"), Ct);

        var second = await client.SendAsync(Request(AiProvider.DeepSeek, "deepseek-flash") with
        {
            Messages = [], Continuation = first.Value.Continuation, ToolResults = [new("call-1", "probe.lookup", """{"value":42}""")],
        }, Ct);

        Assert.True(second.IsSuccess, second.IsFailure ? second.Error.Code : null);
        using var body = JsonDocument.Parse(handler.Requests[1].Body);
        var messages = body.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(["system", "user", "assistant", "tool"], messages.Select(message => message.GetProperty("role").GetString()));
        Assert.Equal("fictional reasoning", messages[2].GetProperty("reasoning_content").GetString());
        Assert.Equal("call-1", messages[3].GetProperty("tool_call_id").GetString());
    }

    [Theory]
    [InlineData("""{"choices":[{"finish_reason":"length","message":{"role":"assistant","content":"x"}}]}""", "incomplete")]
    [InlineData("""{"choices":[{"finish_reason":"content_filter","message":{"role":"assistant","content":null}}]}""", "refusal")]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"no","refusal":"I cannot"}}]}""", "refusal")]
    public async Task A_cut_or_refused_answer_is_a_terminal_state_without_calls(string json, string state)
    {
        var client = new ChatCompletionsConversationClient(new Factory(new Recorder(json)), Transport());
        var result = await client.SendAsync(Request(AiProvider.DeepSeek, "deepseek-flash"), Ct);
        Assert.Equal(state, result.Value.State);
        Assert.Empty(result.Value.ToolCalls);
    }

    [Theory]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"Plain text"}}]}""", "Ai.Assistant.InvalidOutput")]
    [InlineData("""{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","tool_calls":[{"id":"c","type":"function","function":{"name":"unknown_tool","arguments":"{}"}}]}}]}""", "Ai.Assistant.ToolRejected")]
    [InlineData("""{"choices":[{"finish_reason":"tool_calls","message":{"role":"assistant","tool_calls":[{"id":"c","type":"function","function":{"name":"probe_lookup","arguments":"not json"}}]}}]}""", "Ai.Assistant.InvalidOutput")]
    [InlineData("""{"choices":[]}""", "Ai.Assistant.InvalidOutput")]
    public async Task A_model_that_does_not_call_a_known_tool_with_valid_arguments_is_rejected(string json, string code)
    {
        var client = new ChatCompletionsConversationClient(new Factory(new Recorder(json)), Transport());
        Assert.Equal(code, (await client.SendAsync(Request(AiProvider.OpenAICompatible, "local-model", "https://llm.example.com/v1"), Ct)).Error.Code);
    }

    [Theory]
    [InlineData(401, "Ai.Assistant.ProviderCredentialRejected")]
    [InlineData(402, "Ai.Assistant.ProviderLimited")]
    [InlineData(429, "Ai.Assistant.ProviderLimited")]
    [InlineData(404, "Ai.Assistant.ProviderModelRejected")]
    [InlineData(422, "Ai.Assistant.ProviderRejected")]
    [InlineData(503, "Ai.Assistant.ProviderUncertain")]
    public async Task Provider_statuses_keep_their_meaning_without_reading_the_body(int status, string code)
    {
        var handler = new Recorder("""{"error":{"message":"fictional-key leaked"}}""") { Status = (HttpStatusCode)status };
        var client = new ChatCompletionsConversationClient(new Factory(handler), Transport());
        var result = await client.SendAsync(Request(AiProvider.DeepSeek, "deepseek-flash"), Ct);
        Assert.Equal(code, result.Error.Code);
        Assert.DoesNotContain("leaked", result.Error.ToString(), StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(AiProvider.OpenAICompatible, null)]
    [InlineData(AiProvider.OpenAICompatible, "http://llm.example.com")]
    [InlineData(AiProvider.AlibabaModelStudio, "mars-1")]
    [InlineData(AiProvider.DeepSeek, "https://evil.example.com")]
    public async Task A_destination_that_does_not_fit_sends_nothing(AiProvider provider, string? endpoint)
    {
        var handler = new Recorder("{}");
        var client = new ChatCompletionsConversationClient(new Factory(handler), Transport());
        Assert.Equal("Ai.Assistant.Invalid", (await client.SendAsync(Request(provider, "fictional-model", endpoint), Ct)).Error.Code);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.0.10")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    public void The_public_only_connection_refuses_internal_addresses(string address) =>
        Assert.False(PublicDestinationHandler.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("2001:4860:4860::8888")]
    public void The_public_only_connection_admits_public_addresses(string address) =>
        Assert.True(PublicDestinationHandler.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task The_public_only_connection_does_not_reach_a_name_that_resolves_to_loopback()
    {
        using var http = new HttpClient(PublicDestinationHandler.Create());
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() => http.GetAsync(new Uri("https://localhost:1/v1/models"), Ct));
        Assert.IsType<BlockedDestinationException>(failure.InnerException);
    }

    [Fact]
    public async Task Gemini_speaks_generate_content_with_its_header_and_json_schema_tools()
    {
        var handler = new Recorder(GeminiCall("probe_lookup", """{"code":"ABC"}""", signature: "fictional-signature"));
        var client = new GeminiConversationClient(new HttpClient(handler) { BaseAddress = AiProviderDestinations.Gemini }, Transport());

        var result = await client.SendAsync(Request(AiProvider.Gemini, "models/gemini-2.5-flash"), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        var sent = Assert.Single(handler.Requests);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent", sent.Url);
        Assert.Equal("fictional-key", sent.GoogleKey);
        Assert.Null(sent.Authorization);
        Assert.DoesNotContain("fictional-key", sent.Body, StringComparison.Ordinal);
        using var body = JsonDocument.Parse(sent.Body);
        var declaration = body.RootElement.GetProperty("tools")[0].GetProperty("functionDeclarations")[0];
        Assert.Equal("probe_lookup", declaration.GetProperty("name").GetString());
        Assert.Equal("object", declaration.GetProperty("parametersJsonSchema").GetProperty("type").GetString());
        Assert.Equal(256, body.RootElement.GetProperty("generationConfig").GetProperty("maxOutputTokens").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("toolConfig", out _));
        Assert.Equal("user", body.RootElement.GetProperty("contents")[0].GetProperty("role").GetString());
        var call = Assert.Single(result.Value.ToolCalls);
        Assert.Equal("probe.lookup", call.Name);
        Assert.Equal((20L, 7L), (result.Value.Usage!.InputTokens!.Value, result.Value.Usage.OutputTokens!.Value));
    }

    [Fact]
    public async Task Gemini_enforces_the_preferred_tool_with_any_mode_and_allowed_function_names()
    {
        var handler = new Recorder(GeminiCall("probe_lookup", """{"code":"ABC"}"""));
        var client = new GeminiConversationClient(new HttpClient(handler) { BaseAddress = AiProviderDestinations.Gemini }, Transport());

        var undeclared = await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash") with { PreferredToolName = "unknown.tool" }, Ct);
        Assert.Equal("Ai.Assistant.Invalid", undeclared.Error.Code);
        Assert.Empty(handler.Requests);

        var result = await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash") with { PreferredToolName = "probe.lookup" }, Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var config = body.RootElement.GetProperty("toolConfig").GetProperty("functionCallingConfig");
        Assert.Equal("ANY", config.GetProperty("mode").GetString());
        Assert.Equal(["probe_lookup"], config.GetProperty("allowedFunctionNames").EnumerateArray().Select(name => name.GetString()));
    }

    [Fact]
    public async Task Gemini_gets_its_content_back_verbatim_and_the_function_response_by_name()
    {
        var handler = new Recorder(GeminiCall("probe_lookup", """{"code":"ABC"}""", signature: "fictional-signature"),
            GeminiCall("probe_answer", """{"value":42}"""));
        var client = new GeminiConversationClient(new HttpClient(handler) { BaseAddress = AiProviderDestinations.Gemini }, Transport());
        var first = await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash"), Ct);
        var callId = first.Value.ToolCalls[0].CallId;

        var second = await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash") with
            { Messages = [], Continuation = first.Value.Continuation, ToolResults = [new(callId, "probe.lookup", """{"value":42}""")] }, Ct);

        Assert.True(second.IsSuccess, second.IsFailure ? second.Error.Code : null);
        using var body = JsonDocument.Parse(handler.Requests[1].Body);
        var contents = body.RootElement.GetProperty("contents").EnumerateArray().ToArray();
        Assert.Equal(["user", "model", "user"], contents.Select(content => content.GetProperty("role").GetString()));
        Assert.Equal("fictional-signature", contents[1].GetProperty("parts")[0].GetProperty("thoughtSignature").GetString());
        var response = contents[2].GetProperty("parts")[0].GetProperty("functionResponse");
        Assert.Equal("probe_lookup", response.GetProperty("name").GetString());
        Assert.Equal(42, response.GetProperty("response").GetProperty("value").GetInt32());
        Assert.False(response.TryGetProperty("id", out _));
        Assert.NotEqual(callId, second.Value.ToolCalls[0].CallId);
    }

    [Theory]
    [InlineData("""{"candidates":[{"finishReason":"MAX_TOKENS","content":{"role":"model","parts":[]}}]}""", "incomplete")]
    [InlineData("""{"candidates":[{"finishReason":"SAFETY"}]}""", "refusal")]
    [InlineData("""{"promptFeedback":{"blockReason":"PROHIBITED_CONTENT"}}""", "refusal")]
    public async Task Gemini_cut_or_blocked_answers_are_terminal_states(string json, string state)
    {
        var client = new GeminiConversationClient(new HttpClient(new Recorder(json)) { BaseAddress = AiProviderDestinations.Gemini }, Transport());
        Assert.Equal(state, (await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash"), Ct)).Value.State);
    }

    [Theory]
    [InlineData("""{"candidates":[{"finishReason":"MALFORMED_FUNCTION_CALL"}]}""")]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[{"text":"Plain answer"}]}}]}""")]
    [InlineData("""{"candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[{"executableCode":{"code":"x"}}]}}]}""")]
    public async Task Gemini_answers_without_a_valid_call_are_rejected(string json)
    {
        var client = new GeminiConversationClient(new HttpClient(new Recorder(json)) { BaseAddress = AiProviderDestinations.Gemini }, Transport());
        Assert.Equal("Ai.Assistant.InvalidOutput", (await client.SendAsync(Request(AiProvider.Gemini, "gemini-2.5-flash"), Ct)).Error.Code);
    }

    [Fact]
    public async Task Gemini_catalog_reads_every_page_and_what_each_model_generates()
    {
        var handler = new Recorder(
            """{"models":[{"name":"models/gemini-2.5-flash","displayName":"Gemini 2.5 Flash","supportedGenerationMethods":["generateContent","countTokens"]}],"nextPageToken":"page-2"}""",
            """{"models":[{"name":"models/text-embedding-004","displayName":"Embedding","supportedGenerationMethods":["embedContent"]}]}""");
        var client = new GeminiModelsClient(new HttpClient(handler) { BaseAddress = AiProviderDestinations.Gemini },
            new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));

        var result = await client.ListModelsAsync(new(AiProvider.Gemini, "fictional-key"), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        Assert.Equal([("gemini-2.5-flash", AiModelCapability.Supported), ("text-embedding-004", AiModelCapability.Unsupported)],
            result.Value.Models.Select(model => (model.Id, model.TextGeneration)));
        Assert.Contains("pageToken=page-2", handler.Requests[1].Url, StringComparison.Ordinal);
        Assert.All(handler.Requests, request => Assert.Equal(("GET", "fictional-key"), (request.Method, request.GoogleKey)));
    }

    [Fact]
    public async Task Gemini_catalog_with_a_repeated_page_token_is_never_partial()
    {
        var page = """{"models":[{"name":"models/a"}],"nextPageToken":"same"}""";
        var client = new GeminiModelsClient(new HttpClient(new Recorder(page, page, page)) { BaseAddress = AiProviderDestinations.Gemini },
            new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ResponseInvalid", (await client.ListModelsAsync(new(AiProvider.Gemini, "fictional-key"), Ct)).Error.Code);
    }

    [Fact]
    public async Task OpenRouter_public_catalog_reads_large_lists_with_model_ids_and_capabilities_without_a_key()
    {
        var handler = new Recorder("""
            {"data":[{"id":"~vendor/model:free","canonical_slug":"vendor/model-2026-11","name":"Vendor Model","architecture":{"output_modalities":["text"]},"supported_parameters":["tools"],
            "pricing":{"prompt":"0.0000004","completion":"0.0000016","input_cache_read":"0.0000001","input_cache_write":"0.0000005","request":"0.002"}},
            {"id":"openrouter/auto","pricing":{"prompt":"-1","completion":"-1"}},
            {"id":"vendor/other","architecture":{"output_modalities":["image"]},"supported_parameters":[]}]}
            """ + new string(' ', 1000000));
        var client = new ChatCompletionsModelsClient(AiProvider.OpenRouter, new Factory(handler),
            new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        var result = await client.ListModelsAsync(new(AiProvider.OpenRouter, "never-forward"), Ct);

        var sent = Assert.Single(handler.Requests);
        Assert.Equal("https://openrouter.ai/api/v1/models", sent.Url);
        Assert.Null(sent.Authorization);
        Assert.Equal([("openrouter/auto", AiModelCapability.Unknown, AiModelCapability.Unknown),
            ("vendor/other", AiModelCapability.Unsupported, AiModelCapability.Unsupported),
            ("~vendor/model:free", AiModelCapability.Supported, AiModelCapability.Supported)],
            result.Value.Models.Select(model => (model.Id, model.TextGeneration, model.Tools)));
        var priced = Assert.Single(result.Value.Models, model => model.Id == "~vendor/model:free");
        Assert.Equal("vendor/model-2026-11", priced.CanonicalSlug);
        Assert.Equal(new AiModelPricingResponse(0.4m, 1.6m, 0.1m, 0.5m, 0.002m), priced.Pricing);
        Assert.Null(Assert.Single(result.Value.Models, model => model.Id == "openrouter/auto").Pricing);
    }

    [Theory]
    [InlineData(AiProvider.DeepSeek, null, "https://api.deepseek.com/models")]
    [InlineData(AiProvider.AlibabaModelStudio, "cn-beijing", "https://dashscope.aliyuncs.com/compatible-mode/v1/models")]
    [InlineData(AiProvider.OpenAICompatible, "https://llm.example.com/api", "https://llm.example.com/api/models")]
    public async Task Chat_completions_catalogs_list_the_account_models(AiProvider provider, string? endpoint, string url)
    {
        var handler = new Recorder("""{"object":"list","data":[{"id":"deepseek-flash","object":"model","owned_by":"x","output_modalities":["text"]},{"id":"other-model","object":"model"}]}""");
        var client = new ChatCompletionsModelsClient(provider, new Factory(handler), new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));

        var result = await client.ListModelsAsync(new(provider, "fictional-key") { Endpoint = endpoint }, Ct);

        Assert.True(result.Value.Available);
        Assert.Equal([("deepseek-flash", AiModelCapability.Supported), ("other-model", AiModelCapability.Unknown)],
            result.Value.Models.Select(model => (model.Id, model.TextGeneration)));
        Assert.Equal((url, "GET", "Bearer fictional-key"), (handler.Requests[0].Url, handler.Requests[0].Method, handler.Requests[0].Authorization));
    }

    [Theory]
    [InlineData(AiProvider.AlibabaModelStudio, "ap-southeast-1", HttpStatusCode.NotFound)]
    [InlineData(AiProvider.OpenAICompatible, "https://llm.example.com/v1", HttpStatusCode.MethodNotAllowed)]
    public async Task A_provider_without_a_model_list_answers_the_catalog_as_not_available(AiProvider provider, string endpoint, HttpStatusCode status)
    {
        var handler = new Recorder("{}") { Status = status };
        var client = new ChatCompletionsModelsClient(provider, new Factory(handler), new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        var result = await client.ListModelsAsync(new(provider, "fictional-key") { Endpoint = endpoint }, Ct);
        Assert.True(result.IsSuccess);
        Assert.False(result.Value.Available);
        Assert.Empty(result.Value.Models);
    }

    [Fact]
    public async Task DeepSeek_without_its_model_list_is_an_error_not_an_empty_catalog()
    {
        var handler = new Recorder("{}") { Status = HttpStatusCode.NotFound };
        var client = new ChatCompletionsModelsClient(AiProvider.DeepSeek, new Factory(handler), new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ModelUnavailable", (await client.ListModelsAsync(new(AiProvider.DeepSeek, "fictional-key"), Ct)).Error.Code);
    }

    private static string ChatToolCall(string id, string name, string arguments, string? reasoning = null) =>
        $$$"""{"id":"chatcmpl-fiction","choices":[{"index":0,"finish_reason":"tool_calls","message":{"role":"assistant","content":null{{{(reasoning is null ? "" : $",\"reasoning_content\":\"{reasoning}\"")}}},"tool_calls":[{"id":"{{{id}}}","type":"function","function":{"name":"{{{name}}}","arguments":"{{{arguments}}}"}}]}}],"usage":{"prompt_tokens":12,"completion_tokens":3}}""";

    private static string GeminiCall(string name, string args, string? signature = null) =>
        $$$"""{"candidates":[{"finishReason":"STOP","content":{"role":"model","parts":[{"functionCall":{"name":"{{{name}}}","args":{{{args}}}}{{{(signature is null ? "" : $",\"thoughtSignature\":\"{signature}\"")}}}}]}}],"usageMetadata":{"promptTokenCount":20,"candidatesTokenCount":4,"thoughtsTokenCount":3}}""";

    private sealed record Sent(string Method, string Url, string? Authorization, string? GoogleKey, string Body);

    private sealed class Recorder(params string[] answers) : HttpMessageHandler
    {
        private int next;
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public List<Sent> Requests { get; } = [];
        public string? ClientName { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new(request.Method.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("x-goog-api-key", out var keys) ? keys.Single() : null, body));
            var answer = answers[Math.Min(next++, answers.Length - 1)];
            return new HttpResponseMessage(Status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Factory(Recorder handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            handler.ClientName = name;
            return new HttpClient(handler, disposeHandler: false);
        }
    }
}
