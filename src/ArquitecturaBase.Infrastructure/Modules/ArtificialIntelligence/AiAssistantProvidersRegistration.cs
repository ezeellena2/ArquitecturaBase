using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Anthropic;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Gemini;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.OpenAI;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;

internal static class AiAssistantProvidersRegistration
{
    internal const string OpenAiConversationHttpClientName = "AiAssistantOpenAI";
    internal const string OpenAiAudioHttpClientName = "AiAssistantOpenAIAudio";
    internal const string OpenAiDocumentHttpClientName = "AiAssistantOpenAIDocument";
    internal const string AnthropicConversationHttpClientName = "AiAssistantAnthropic";
    internal const string GeminiConversationHttpClientName = "AiAssistantGemini";
    // I6: a provider that does not accept the connection fails in seconds, as unavailable, instead of taking the request's whole timeout.
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    internal static void AddAiAssistantProvidersAndProtection(this IServiceCollection services)
    {
        services.AddSingleton<IAiConversationProtector, AesGcmAiAssistantContentProtector>();
        services.AddSingleton<IAiAssistantRequestFingerprint, HmacAiAssistantRequestFingerprint>();
        services.AddSingleton<LlmConversationHttpTransport>();
        Configure(services.AddHttpClient<OpenAiConversationClient>(OpenAiConversationHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.openai.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        Configure(services.AddHttpClient<AnthropicConversationClient>(AnthropicConversationHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.anthropic.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        Configure(services.AddHttpClient<GeminiConversationClient>(GeminiConversationHttpClientName,
            client => { client.BaseAddress = AiProviderDestinations.Gemini; client.Timeout = Timeout.InfiniteTimeSpan; }));
        // ADR 0046: DeepSeek and Model Studio by their fixed hosts; a compatible service only through the public-only connection.
        Configure(services.AddHttpClient(ChatCompletionsConversationClient.FixedHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan));
        services.AddHttpClient(ChatCompletionsConversationClient.CustomHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers().RemoveAllResilienceHandlers().ConfigurePrimaryHttpMessageHandler(PublicDestinationHandler.Create);
        services.AddSingleton<ChatCompletionsConversationClient>();
        Configure(services.AddHttpClient<ILlmAudioTranscriptionClient, OpenAiAudioTranscriptionClient>(OpenAiAudioHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.openai.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        Configure(services.AddHttpClient<ILlmDocumentReadingClient, OpenAiDocumentReadingClient>(OpenAiDocumentHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.openai.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        services.AddTransient<ILlmConversationClient, LlmConversationClient>();
    }

    private static void Configure(IHttpClientBuilder client) => client.RemoveAllLoggers().RemoveAllResilienceHandlers()
        .ConfigurePrimaryHttpMessageHandler(ProviderHandler);

    // No redirects, resilience or retries: a billable POST is sent once.
    internal static SocketsHttpHandler ProviderHandler() =>
        new() { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2), ConnectTimeout = ConnectTimeout };
}
