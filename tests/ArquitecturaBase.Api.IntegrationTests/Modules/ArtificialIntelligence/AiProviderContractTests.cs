using System.Net;
using System.Text;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.OpenAI;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Anthropic;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

public sealed class AiProviderContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    public async Task Catalogs_use_authenticated_gets_and_list_all_pages_without_generating_text(AiProvider provider)
    {
        using var handler = new CatalogHandler(provider);
        using var http = new HttpClient(handler) { BaseAddress = new Uri(provider == AiProvider.OpenAI ? "https://api.openai.com/" : "https://api.anthropic.com/") };
        var transport = new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System);
        ILlmProviderClient client = provider == AiProvider.OpenAI ? new OpenAiResponsesClient(http, transport) : new AnthropicMessagesClient(http, transport);
        var result = await client.ListModelsAsync(new(provider, "fictional-key"), Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(["a-model", "z-model"], result.Value.Models.Select(x => x.Id));
        Assert.True(result.Value.Available);
        Assert.Equal(provider == AiProvider.OpenAI ? 1 : 2, handler.Calls);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{\"data\":{}}")]
    [InlineData("{\"data\":[{\"id\":\"\"}]}")]
    [InlineData("{\"data\":[{\"id\":\"bad model\"}]}")]
    public async Task Malformed_catalogs_do_not_become_an_empty_success(string json)
    {
        using var http = new HttpClient(new RawHandler(json)) { BaseAddress = new Uri("https://api.openai.com/") };
        var client = new OpenAiResponsesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ResponseInvalid", (await client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct)).Error.Code);
    }

    [Fact]
    public async Task A_catalog_timeout_is_unavailable_and_does_not_claim_billable_uncertainty()
    {
        using var handler = new TimeoutHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.openai.com/") };
        var client = new OpenAiResponsesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions { TimeoutSeconds = 1 }), TimeProvider.System));
        Assert.Equal("Ai.Provider.Unavailable", (await client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct)).Error.Code);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData("{\"data\":[],\"has_more\":true,\"last_id\":\"cursor\"}")]
    [InlineData("{\"data\":[{\"id\":\"model\"}],\"has_more\":true}")]
    [InlineData("{\"data\":[{\"id\":\"model\"}],\"has_more\":\"yes\"}")]
    [InlineData("{\"data\":[{\"id\":\"model\"}]}")]
    public async Task Incomplete_anthropic_pagination_never_returns_a_partial_catalog(string json)
    {
        using var http = new HttpClient(new RawHandler(json)) { BaseAddress = new Uri("https://api.anthropic.com/") };
        var client = new AnthropicMessagesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ResponseInvalid", (await client.ListModelsAsync(new(AiProvider.Anthropic, "fictional-key"), Ct)).Error.Code);
    }

    [Fact]
    public async Task Repeated_anthropic_cursors_terminate_without_returning_a_partial_list()
    {
        const string json = "{\"data\":[{\"id\":\"model\"}],\"has_more\":true,\"last_id\":\"model\"}";
        using var http = new HttpClient(new RawHandler(json)) { BaseAddress = new Uri("https://api.anthropic.com/") };
        var client = new AnthropicMessagesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ResponseInvalid", (await client.ListModelsAsync(new(AiProvider.Anthropic, "fictional-key"), Ct)).Error.Code);
    }

    private sealed class CatalogHandler(AiProvider provider) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/v1/models", request.RequestUri!.AbsolutePath);
            Assert.Null(request.Content);
            Assert.DoesNotContain("fictional-key", request.RequestUri.Query, StringComparison.Ordinal);
            string json;
            if (provider == AiProvider.OpenAI)
            {
                Assert.Equal("fictional-key", request.Headers.Authorization!.Parameter);
                json = "{\"data\":[{\"id\":\"z-model\"},{\"id\":\"a-model\"},{\"id\":\"a-model\"}]}";
            }
            else
            {
                Assert.Equal("fictional-key", Assert.Single(request.Headers.GetValues("x-api-key")));
                Assert.Equal("2023-06-01", Assert.Single(request.Headers.GetValues("anthropic-version")));
                if (Calls == 1) json = "{\"data\":[{\"id\":\"z-model\",\"display_name\":\"Z model\"}],\"has_more\":true,\"last_id\":\"z-model\"}";
                else
                {
                    Assert.Contains("after_id=z-model", request.RequestUri.Query, StringComparison.Ordinal);
                    json = "{\"data\":[{\"id\":\"a-model\",\"display_name\":\"A model\"}],\"has_more\":false,\"last_id\":\"a-model\"}";
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Service_defaults_do_not_retry_and_busy_catalogs_do_not_queue()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddServiceDefaults();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddArtificialIntelligenceInfrastructure(builder.Configuration);
        using var handler = new ControlledHandler();
        builder.Services.AddHttpClient(ArtificialIntelligenceInfrastructureRegistration.OpenAiHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        using var provider = builder.Services.BuildServiceProvider();
        var client = provider.GetRequiredService<ILlmClient>();
        var first = client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct);
        var second = client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct);
        await handler.Started.Task.WaitAsync(Ct);
        Assert.Equal("Ai.Provider.Busy", (await client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct)).Error.Code);
        handler.Release.SetResult();
        Assert.Equal("Ai.Provider.Unavailable", (await first).Error.Code);
        Assert.Equal("Ai.Provider.Unavailable", (await second).Error.Code);
        Assert.Equal(2, handler.Calls);
    }

    private sealed class ControlledHandler : HttpMessageHandler
    {
        private int _calls;
        public int Calls => _calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 2) Started.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }
    private sealed class TimeoutHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Oversized_catalog_is_rejected_before_parsing()
    {
        using var http = new HttpClient(new RawHandler(new string('a', 65537))) { BaseAddress = new Uri("https://api.openai.com/") };
        var client = new OpenAiResponsesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        Assert.Equal("Ai.Provider.ResponseInvalid", (await client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct)).Error.Code);
    }

    private sealed class RawHandler(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("fictional-key", request.Headers.Authorization?.Parameter
                ?? (request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    [Theory]
    [InlineData(401, "Ai.Provider.CredentialInvalid")]
    [InlineData(429, "Ai.Provider.RateLimited")]
    [InlineData(503, "Ai.Provider.Unavailable")]
    public async Task Provider_errors_are_normalized_without_returning_or_repeating_their_body(int status, string code)
    {
        using var handler = new RawHandler("{\"error\":{\"message\":\"fictional-key\",\"type\":\"api_error\"}}", (HttpStatusCode)status);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.openai.com/") };
        var client = new OpenAiResponsesClient(http, new LlmHttpTransport(Options.Create(new AiTransportOptions()), TimeProvider.System));
        var result = await client.ListModelsAsync(new(AiProvider.OpenAI, "fictional-key"), Ct);
        Assert.Equal(code, result.Error.Code);
        Assert.DoesNotContain("fictional-key", result.Error.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, handler.Calls);
    }
}
