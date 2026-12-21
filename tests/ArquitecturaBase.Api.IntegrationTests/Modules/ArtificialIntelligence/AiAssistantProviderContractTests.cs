using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Anthropic;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.OpenAI;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http.Resilience;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

public sealed partial class AiAssistantProviderContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string EmptySchema = "{\"type\":\"object\",\"properties\":{},\"required\":[],\"additionalProperties\":false}";
    private const string OpenAiTool = "{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\",\"id\":\"reason-1\",\"summary\":[],\"encrypted_content\":\"opaque\"},{\"type\":\"function_call\",\"id\":\"item-1\",\"call_id\":\"call-1\",\"name\":\"users_summary\",\"arguments\":\"{}\",\"status\":\"completed\"}],\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}";
    private const string AnthropicTool = "{\"type\":\"message\",\"role\":\"assistant\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"thinking\",\"thinking\":\"private\",\"signature\":\"opaque\"},{\"type\":\"tool_use\",\"id\":\"call-1\",\"name\":\"users_summary\",\"input\":{}}],\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}";

    private static LlmConversationRequest Request(AiProvider provider) => new(provider, "fictional-model", "fictional-key", "Query authorized facts.",
        [new("user", "How many accounts?")], [new("users.summary", "Count accounts.", EmptySchema), new("assistant_answer", "Publish a validated answer.", EmptySchema)],
        [], null, 1500, 262144, 131072);

    private static ILlmConversationClient Client(AiProvider provider, HttpClient http, TimeProvider? clock = null, AiAssistantLimits? limits = null)
    {
        var transport = new LlmConversationHttpTransport(limits ?? new AiAssistantLimits(), clock ?? TimeProvider.System);
        return provider == AiProvider.OpenAI ? new OpenAiConversationClient(http, transport) : new AnthropicConversationClient(http, transport);
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Generation_uses_fixed_origins_explicit_model_and_credentials_per_request(AiProvider provider)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://untrusted.example/") };
        var result = await Client(provider, http).SendAsync(Request(provider), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("tools", result.Value.State);
        Assert.Equal("users.summary", Assert.Single(result.Value.ToolCalls).Name);
        Assert.Equal(new LlmConversationUsage(12, 7), result.Value.Usage);
        Assert.Equal(provider == AiProvider.OpenAI ? "https://api.openai.com/v1/responses" : "https://api.anthropic.com/v1/messages", Assert.Single(handler.Urls));
        Assert.Equal("fictional-key", Assert.Single(handler.Credentials));
        using var body = JsonDocument.Parse(Assert.Single(handler.Bodies));
        Assert.Equal("fictional-model", body.RootElement.GetProperty("model").GetString());
        var tool = body.RootElement.GetProperty("tools")[0];
        Assert.Equal("users_summary", tool.GetProperty("name").GetString());
        using var parameters = JsonDocument.Parse(Request(provider).Tools[0].ParametersJson);
        Assert.True(JsonElement.DeepEquals(parameters.RootElement,
            tool.GetProperty(provider == AiProvider.OpenAI ? "parameters" : "input_schema")));
        if (provider == AiProvider.OpenAI)
        {
            Assert.False(body.RootElement.GetProperty("store").GetBoolean());
            Assert.False(body.RootElement.GetProperty("parallel_tool_calls").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("tool_choice", out _));
            Assert.True(tool.GetProperty("strict").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("previous_response_id", out _));
        }
        else
        {
            Assert.Equal("2023-06-01", Assert.Single(handler.Versions));
            Assert.Equal("Query authorized facts.", body.RootElement.GetProperty("system").GetString());
            var choice = body.RootElement.GetProperty("tool_choice");
            Assert.Equal("auto", choice.GetProperty("type").GetString());
            Assert.True(choice.GetProperty("disable_parallel_tool_use").GetBoolean());
            Assert.False(choice.TryGetProperty("name", out _));
        }
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "function")]
    [InlineData(AiProvider.Anthropic, "tool")]
    public async Task Native_protocols_enforce_the_preferred_tool_and_reject_an_undeclared_choice(AiProvider provider, string choiceType)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler);
        var client = Client(provider, http);

        var undeclared = await client.SendAsync(Request(provider) with { PreferredToolName = "unknown.tool" }, Ct);
        Assert.Equal("Ai.Assistant.Invalid", undeclared.Error.Code);
        Assert.Empty(handler.Bodies);

        var result = await client.SendAsync(Request(provider) with { PreferredToolName = "users.summary" }, Ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        using var body = JsonDocument.Parse(Assert.Single(handler.Bodies));
        var choice = body.RootElement.GetProperty("tool_choice");
        Assert.Equal(choiceType, choice.GetProperty("type").GetString());
        Assert.Equal("users_summary", choice.GetProperty("name").GetString());
        if (provider == AiProvider.Anthropic)
        {
            Assert.True(choice.GetProperty("disable_parallel_tool_use").GetBoolean());
        }
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, false)]
    [InlineData(AiProvider.Anthropic, false)]
    [InlineData(AiProvider.OpenAI, true)]
    [InlineData(AiProvider.Anthropic, true)]
    public async Task Continuation_links_results_even_after_a_definition_is_withdrawn(AiProvider provider, bool withdraw)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool,
            provider == AiProvider.OpenAI
                ? "{\"status\":\"completed\",\"output\":[{\"type\":\"function_call\",\"call_id\":\"call-2\",\"name\":\"assistant_answer\",\"arguments\":\"{}\"}]}"
                : "{\"type\":\"message\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"id\":\"call-2\",\"name\":\"assistant_answer\",\"input\":{}}]}");
        using var http = new HttpClient(handler);
        var client = Client(provider, http);
        var request = Request(provider);
        var first = await client.SendAsync(request, Ct);
        Assert.True(first.IsSuccess);
        var second = await client.SendAsync(request with
        {
            Continuation = first.Value.Continuation,
            Tools = withdraw ? [request.Tools[1]] : request.Tools,
            ToolResults = [new("call-1", "users.summary", "{\"active\":4}")]
        }, Ct);
        Assert.True(second.IsSuccess);
        using var body = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal(withdraw ? 1 : 2, body.RootElement.GetProperty("tools").GetArrayLength());
        var items = body.RootElement.GetProperty(provider == AiProvider.OpenAI ? "input" : "messages");
        Assert.Equal(provider == AiProvider.OpenAI ? 4 : 3, items.GetArrayLength());
        if (provider == AiProvider.OpenAI)
        {
            Assert.Equal("reasoning", items[1].GetProperty("type").GetString());
            Assert.Equal("opaque", items[1].GetProperty("encrypted_content").GetString());
            Assert.Equal("function_call", items[2].GetProperty("type").GetString());
            Assert.Equal("call-1", items[3].GetProperty("call_id").GetString());
            Assert.Equal("{\"active\":4}", items[3].GetProperty("output").GetString());
        }
        else
        {
            Assert.Equal("assistant", items[1].GetProperty("role").GetString());
            Assert.Equal("thinking", items[1].GetProperty("content")[0].GetProperty("type").GetString());
            Assert.Equal("opaque", items[1].GetProperty("content")[0].GetProperty("signature").GetString());
            Assert.Equal("user", items[2].GetProperty("role").GetString());
            Assert.Equal("call-1", items[2].GetProperty("content")[0].GetProperty("tool_use_id").GetString());
        }
    }

    [Fact]
    public async Task OpenAi_preserves_optional_parameters_of_an_owner_validated_contract()
    {
        const string schema = """{"type":"object","properties":{"filter":{"type":"string"}},"required":[],"additionalProperties":false}""";
        using var handler = new RecordingHandler(OpenAiTool);
        using var http = new HttpClient(handler);
        var request = Request(AiProvider.OpenAI);
        var result = await Client(AiProvider.OpenAI, http).SendAsync(request with
        {
            Tools = [.. request.Tools, new("external_123", "Read approved public catalog.", schema) { ValidatedByOwner = true }]
        }, Ct);

        Assert.True(result.IsSuccess);
        using var body = JsonDocument.Parse(Assert.Single(handler.Bodies));
        using var expected = JsonDocument.Parse(schema);
        var tool = body.RootElement.GetProperty("tools")[2];
        Assert.False(tool.GetProperty("strict").GetBoolean());
        Assert.True(JsonElement.DeepEquals(expected.RootElement, tool.GetProperty("parameters")));
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "{\"status\":\"incomplete\"}")]
    [InlineData(AiProvider.Anthropic, "{\"type\":\"message\",\"stop_reason\":\"max_tokens\"}")]
    public async Task Incomplete_output_has_no_publishable_tools_or_continuation(AiProvider provider, string body)
    {
        using var handler = new RecordingHandler(body);
        using var http = new HttpClient(handler);
        var result = await Client(provider, http).SendAsync(Request(provider), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal("incomplete", result.Value.State);
        Assert.Empty(result.Value.ToolCalls);
        Assert.Null(result.Value.Continuation);
        Assert.Null(result.Value.Usage);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "{\"status\":\"incomplete\",\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}", "incomplete")]
    [InlineData(AiProvider.OpenAI, "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"refusal\",\"refusal\":\"Declined\"}]}],\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}", "refusal")]
    [InlineData(AiProvider.Anthropic, "{\"type\":\"message\",\"stop_reason\":\"max_tokens\",\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}", "incomplete")]
    [InlineData(AiProvider.Anthropic, "{\"type\":\"message\",\"stop_reason\":\"refusal\",\"usage\":{\"input_tokens\":12,\"output_tokens\":7}}", "refusal")]
    public async Task Incomplete_and_refused_protocol_responses_preserve_known_usage_without_retry(AiProvider provider, string body, string state)
    {
        using var handler = new RecordingHandler(body);
        using var http = new HttpClient(handler);
        var result = await Client(provider, http).SendAsync(Request(provider), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(state, result.Value.State);
        Assert.Empty(result.Value.ToolCalls);
        Assert.Null(result.Value.Continuation);
        Assert.Equal(12, result.Value.Usage?.InputTokens);
        Assert.Equal(7, result.Value.Usage?.OutputTokens);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI, "not-json")]
    [InlineData(AiProvider.OpenAI, "{\"status\":\"completed\",\"status\":\"completed\",\"output\":[]}")]
    [InlineData(AiProvider.OpenAI, "{\"status\":\"completed\",\"output\":[{\"type\":\"function_call\",\"call_id\":\"id\",\"name\":\"users_summary\",\"arguments\":\"{\\\"x\\\":1,\\\"x\\\":2}\"}]}")]
    [InlineData(AiProvider.Anthropic, "{\"type\":\"message\",\"stop_reason\":\"tool_use\",\"content\":[{\"type\":\"tool_use\",\"id\":\"id\",\"name\":\"users_summary\",\"input\":{\"x\":1,\"x\":2}}]}")]
    public async Task Malformed_or_ambiguous_json_is_rejected_without_repair(AiProvider provider, string body)
    {
        using var handler = new RecordingHandler(body);
        using var http = new HttpClient(handler);
        Assert.Equal("Ai.Assistant.InvalidOutput", (await Client(provider, http).SendAsync(Request(provider), Ct)).Error.Code);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Deadline_uses_fake_time_and_never_retries_a_possible_send(AiProvider provider)
    {
        var clock = new FakeTimeProvider();
        using var handler = new WaitingHandler();
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var sending = Client(provider, http, clock, new AiAssistantLimits { ProviderTimeoutSeconds = 3 }).SendAsync(Request(provider), Ct);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), Ct);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal("Ai.Assistant.ProviderUncertain", (await sending.WaitAsync(Ct)).Error.Code);
        Assert.Equal(1, handler.Calls);
    }

    // I6: by status only, never by the body: the key (401, 403), the account's quota or rate limit (402, 429), the model or the request
    // (400, 404); the rest of 4xx stays a rejection and a 5xx is uncertain, because generation may have started. The status goes with
    // the error for the turn's log.
    [Theory]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.BadRequest, "Ai.Assistant.ProviderModelRejected")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.Unauthorized, "Ai.Assistant.ProviderCredentialRejected")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.PaymentRequired, "Ai.Assistant.ProviderLimited")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.NotFound, "Ai.Assistant.ProviderModelRejected")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.Conflict, "Ai.Assistant.ProviderRejected")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.TooManyRequests, "Ai.Assistant.ProviderLimited")]
    [InlineData(AiProvider.OpenAI, HttpStatusCode.ServiceUnavailable, "Ai.Assistant.ProviderUncertain")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.BadRequest, "Ai.Assistant.ProviderModelRejected")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.Forbidden, "Ai.Assistant.ProviderCredentialRejected")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.NotFound, "Ai.Assistant.ProviderModelRejected")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.UnprocessableEntity, "Ai.Assistant.ProviderRejected")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.TooManyRequests, "Ai.Assistant.ProviderLimited")]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.InternalServerError, "Ai.Assistant.ProviderUncertain")]
    public async Task Http_failures_are_classified_by_status_without_parsing_or_exposing_provider_errors(AiProvider provider, HttpStatusCode status, string code)
    {
        using var handler = new RecordingHandler("{\"error\":{\"code\":\"insufficient_quota\",\"message\":\"private provider body and fictional-key\"}}", status: status);
        using var http = new HttpClient(handler);
        var result = await Client(provider, http).SendAsync(Request(provider), Ct);
        Assert.Equal(code, result.Error.Code);
        Assert.Equal((int)status, AiAssistantErrors.ProviderStatus(result.Error));
        Assert.DoesNotContain("private", result.Error.Description, StringComparison.Ordinal);
        Assert.Single(handler.Bodies);
    }

    // I6: nothing left when the name did not resolve, the connection was refused, TLS failed or the handler's connect timeout expired:
    // unavailable, never uncertain, and never repeated. The handler is the one the registration configures.
    [Theory]
    [InlineData(AiProvider.OpenAI, "refused")]
    [InlineData(AiProvider.OpenAI, "name")]
    [InlineData(AiProvider.OpenAI, "tls")]
    [InlineData(AiProvider.OpenAI, "connectTimeout")]
    [InlineData(AiProvider.Anthropic, "refused")]
    [InlineData(AiProvider.Anthropic, "tls")]
    public async Task A_request_that_never_left_is_unavailable_and_not_uncertain(AiProvider provider, string fault)
    {
        var connection = new ProviderConnectionFailure(fault);
        using var http = new HttpClient(connection.Handler());
        var result = await Client(provider, http).SendAsync(Request(provider), Ct);
        Assert.Equal(AiAssistantErrors.ProviderUnavailable.Code, result.Error.Code);
        Assert.Null(AiAssistantErrors.ProviderStatus(result.Error));
        Assert.Equal(1, connection.Attempts);
    }

    // I6: a canceled request with a TimeoutException inside is read as the handler's connect timeout (nothing left) only because the
    // HttpClient of every assistant client has no timeout of its own, which would throw the same shape after sending; and nothing in
    // between retries or hedges a billable POST. Both with the service defaults, as the app composes them.
    [Fact]
    public void Every_assistant_provider_client_has_the_connect_timeout_without_its_own_timeout_redirects_or_retries()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddArtificialIntelligenceInfrastructure(builder.Configuration);
        using var services = builder.Services.BuildServiceProvider();
        var handlers = services.GetRequiredService<IHttpMessageHandlerFactory>();
        var clients = services.GetRequiredService<IHttpClientFactory>();
        foreach (var name in new[] { AiAssistantProvidersRegistration.OpenAiConversationHttpClientName, AiAssistantProvidersRegistration.AnthropicConversationHttpClientName,
            AiAssistantProvidersRegistration.OpenAiAudioHttpClientName, AiAssistantProvidersRegistration.OpenAiDocumentHttpClientName })
        {
            using var client = clients.CreateClient(name);
            Assert.Equal(Timeout.InfiniteTimeSpan, client.Timeout);
            HttpMessageHandler handler = handlers.CreateHandler(name);
            var between = new List<DelegatingHandler>();
            while (handler is DelegatingHandler delegating)
            {
                between.Add(delegating);
                handler = delegating.InnerHandler!;
            }
            Assert.DoesNotContain(between, delegating => delegating is ResilienceHandler);
            var sockets = Assert.IsType<SocketsHttpHandler>(handler);
            Assert.Equal((TimeSpan.FromSeconds(10), false), (sockets.ConnectTimeout, sockets.AllowAutoRedirect));
        }
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Response_limits_apply_to_content_length_and_chunked_bodies(AiProvider provider)
    {
        foreach (var chunked in new[] { false, true })
        {
            using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool, chunked: chunked);
            using var http = new HttpClient(handler);
            var result = await Client(provider, http).SendAsync(Request(provider) with { MaxResponseBytes = 32 }, Ct);
            Assert.Equal("Ai.Assistant.LimitExceeded", result.Error.Code);
            // AB-433: the cut names its budget, which it reached past, never the body.
            var cut = AiAssistantErrors.LimitOf(result.Error);
            Assert.Equal(("ProviderResponseBytes", 32L), (cut?.Limit, cut?.Maximum));
            Assert.True(cut?.Size > 32);
            Assert.Single(handler.Bodies);
        }
    }

    // AB-433: a step says how many bytes it sent and received, measured on the serialized bodies, so the coordinator can log them.
    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task A_step_reports_the_bytes_it_sent_and_received(AiProvider provider)
    {
        var answer = provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool;
        using var handler = new RecordingHandler(answer);
        using var http = new HttpClient(handler);

        var result = await Client(provider, http).SendAsync(Request(provider), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(Encoding.UTF8.GetByteCount(Assert.Single(handler.Bodies)), result.Value.RequestBytes);
        Assert.Equal(Encoding.UTF8.GetByteCount(answer), result.Value.ResponseBytes);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Serialized_context_and_continuation_have_independent_byte_limits(AiProvider provider)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler);
        var context = await Client(provider, http, limits: new AiAssistantLimits { ContextBytes = 2000 }).SendAsync(Request(provider) with
        {
            Messages = [new("user", new string('é', 1000))]
        }, Ct);
        Assert.Equal("Ai.Assistant.LimitExceeded", context.Error.Code);
        var contextCut = AiAssistantErrors.LimitOf(context.Error);
        Assert.Equal(("ContextBytes", 2000L), (contextCut?.Limit, contextCut?.Maximum));
        Assert.True(contextCut?.Size > 2000);
        Assert.Empty(handler.Bodies);

        var continuation = await Client(provider, http).SendAsync(Request(provider) with { MaxContinuationBytes = 16 }, Ct);
        Assert.Equal("Ai.Assistant.LimitExceeded", continuation.Error.Code);
        var continuationCut = AiAssistantErrors.LimitOf(continuation.Error);
        Assert.Equal(("ContinuationBytes", 16L), (continuationCut?.Limit, continuationCut?.Maximum));
        Assert.True(continuationCut?.Size > 16);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Non_json_success_is_not_accepted_as_a_model_result(AiProvider provider)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool, mediaType: "text/html");
        using var http = new HttpClient(handler);
        Assert.Equal("Ai.Assistant.InvalidOutput", (await Client(provider, http).SendAsync(Request(provider), Ct)).Error.Code);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Missing_usage_is_unknown_and_zero_usage_remains_known(AiProvider provider)
    {
        var sample = provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool;
        const string usage = ",\"usage\":{\"input_tokens\":12,\"output_tokens\":7}";
        using var handler = new RecordingHandler(sample.Replace(usage, "", StringComparison.Ordinal),
            sample.Replace(usage, ",\"usage\":{\"input_tokens\":0,\"output_tokens\":0}", StringComparison.Ordinal));
        using var http = new HttpClient(handler);
        var client = Client(provider, http);
        var unknown = await client.SendAsync(Request(provider), Ct);
        Assert.True(unknown.IsSuccess);
        Assert.Null(unknown.Value.Usage);
        var known = await client.SendAsync(Request(provider), Ct);
        Assert.True(known.IsSuccess);
        Assert.Equal(new LlmConversationUsage(0, 0), known.Value.Usage);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Invented_tools_and_repeated_call_identifiers_are_rejected(AiProvider provider)
    {
        var sample = provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool;
        using var handler = new RecordingHandler(sample.Replace("users_summary", "run_sql", StringComparison.Ordinal), sample);
        using var http = new HttpClient(handler);
        var client = Client(provider, http);
        Assert.Equal("Ai.Assistant.ToolRejected", (await client.SendAsync(Request(provider), Ct)).Error.Code);
        var valid = await client.SendAsync(Request(provider), Ct);
        Assert.True(valid.IsSuccess);
        var repeated = await client.SendAsync(Request(provider) with
        {
            Continuation = valid.Value.Continuation,
            ToolResults = [new("call-1", "users.summary", "{}")]
        }, Ct);
        Assert.Equal("Ai.Assistant.InvalidOutput", repeated.Error.Code);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Invalid_continuations_and_mismatched_results_do_not_send_another_request(AiProvider provider)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler);
        var client = Client(provider, http);
        Assert.Equal("Ai.Assistant.Invalid", (await client.SendAsync(Request(provider) with { Continuation = "{\"version\":\"bad\"}" }, Ct)).Error.Code);
        Assert.Empty(handler.Bodies);
        var first = await client.SendAsync(Request(provider), Ct);
        Assert.True(first.IsSuccess);
        var mismatched = await client.SendAsync(Request(provider) with
        {
            Continuation = first.Value.Continuation,
            ToolResults = [new("foreign-call", "users.summary", "{}")]
        }, Ct);
        Assert.Equal("Ai.Assistant.Invalid", mismatched.Error.Code);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Cancellation_before_send_is_known_and_after_send_is_uncertain(AiProvider provider)
    {
        using var handler = new WaitingHandler();
        using var http = new HttpClient(handler);
        var client = Client(provider, http);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Equal("Ai.Assistant.Canceled", (await client.SendAsync(Request(provider), canceled.Token)).Error.Code);
        Assert.Equal(0, handler.Calls);
        using var active = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var sending = client.SendAsync(Request(provider), active.Token);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(2), Ct);
        active.Cancel();
        Assert.Equal("Ai.Assistant.ProviderUncertain", (await sending.WaitAsync(Ct)).Error.Code);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Alias_collisions_cannot_change_the_tool_catalog(AiProvider provider)
    {
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler);
        var result = await Client(provider, http).SendAsync(Request(provider) with
        {
            Tools = [new("users.summary", "First.", EmptySchema), new("users_summary", "Second.", EmptySchema)]
        }, Ct);
        Assert.Equal("Ai.Assistant.Invalid", result.Error.Code);
        Assert.Empty(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Service_defaults_never_retry_assistant_generation_posts(AiProvider provider)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddArtificialIntelligenceInfrastructure(builder.Configuration);
        builder.Services.AddSingleton<ArquitecturaBase.Application.Interfaces.Integrations.Files.IPrivateFileStore>(
            new ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence.AudioNormalizationFiles(null));
        using var handler = new RecordingHandler("{}", status: HttpStatusCode.ServiceUnavailable);
        builder.Services.AddHttpClient(provider == AiProvider.OpenAI ? "AiAssistantOpenAI" : "AiAssistantAnthropic")
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        using var services = builder.Services.BuildServiceProvider();
        var result = await services.GetRequiredService<ILlmConversationClient>().SendAsync(Request(provider), Ct);
        Assert.Equal("Ai.Assistant.ProviderUncertain", result.Error.Code);
        Assert.Single(handler.Bodies);
    }

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Operational_sizes_observe_actual_utf8_context_and_continuation_without_private_tags(AiProvider provider)
    {
        var active = new AsyncLocal<bool> { Value = true };
        var sizes = new List<(string Name, int Bytes, int Tags)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, observed) =>
        {
            if (instrument.Meter.Name == "ArquitecturaBase.AiAssistant" &&
                instrument.Name is "ai.assistant.context.bytes" or "ai.assistant.continuation.bytes")
                observed.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((instrument, bytes, tags, _) =>
        {
            if (active.Value) sizes.Add((instrument.Name, bytes, tags.Length));
        });
        listener.Start();
        using var handler = new RecordingHandler(provider == AiProvider.OpenAI ? OpenAiTool : AnthropicTool);
        using var http = new HttpClient(handler);
        var result = await Client(provider, http).SendAsync(Request(provider) with
        { Messages = [new("user", "¿Qué cuentas están activas? 日本語")] }, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(Encoding.UTF8.GetByteCount(Assert.Single(handler.Bodies)),
            Assert.Single(sizes, item => item.Name == "ai.assistant.context.bytes").Bytes);
        Assert.Equal(Encoding.UTF8.GetByteCount(result.Value.Continuation!),
            Assert.Single(sizes, item => item.Name == "ai.assistant.continuation.bytes").Bytes);
        Assert.All(sizes, item => Assert.Equal(0, item.Tags));
        active.Value = false;
    }

    private sealed class RecordingHandler(string body, string? secondBody = null, HttpStatusCode status = HttpStatusCode.OK,
        string mediaType = "application/json", bool chunked = false) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public List<string> Urls { get; } = [];
        public List<string> Credentials { get; } = [];
        public List<string> Versions { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Urls.Add(request.RequestUri!.AbsoluteUri);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            Credentials.Add(request.Headers.Authorization?.Parameter ?? Assert.Single(request.Headers.GetValues("x-api-key")));
            if (request.Headers.TryGetValues("anthropic-version", out var values)) Versions.Add(Assert.Single(values));
            var text = Bodies.Count > 1 ? secondBody ?? body : body;
            if (chunked)
            {
                var content = new StreamContent(new NonSeekingStream(Encoding.UTF8.GetBytes(text)));
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(mediaType);
                return new HttpResponseMessage(status) { Content = content };
            }
            return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, mediaType) };
        }
    }

    private sealed class NonSeekingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class WaitingHandler : HttpMessageHandler
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Json("{}");
        }
    }
}
