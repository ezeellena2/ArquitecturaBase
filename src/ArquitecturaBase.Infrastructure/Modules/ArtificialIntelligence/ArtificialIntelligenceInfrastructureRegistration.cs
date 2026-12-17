using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Caching;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Messaging;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.OpenAI;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Anthropic;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Gemini;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Places;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using Microsoft.Extensions.Options;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
public static class ArtificialIntelligenceInfrastructureRegistration
{
    public const string OpenAiHttpClientName = "AiOpenAI";
    public const string AnthropicHttpClientName = "AiAnthropic";
    public const string GeminiHttpClientName = "AiGemini";
    public const string GooglePlacesHttpClientName = "AiGooglePlaces";

    /// <summary>ADR 0039: la cola de los turnos del asistente, que corre tantos a la vez como lugares tiene (sus carriles de antes).</summary>
    internal const string AssistantQueue = "ai-assistant";
    public static IServiceCollection AddArtificialIntelligenceInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        if (services.Any(x => x.ServiceType == typeof(IAiSecretProtector))) return services;
        services.AddOptions<AiSecretProtectionOptions>().Bind(configuration.GetSection("ArtificialIntelligence:SecretProtection"))
            .Validate(x => x.IsValid(), "Configure ArtificialIntelligence:SecretProtection with an installation ID, active key ID and external 256-bit keys.").ValidateOnStart();
        services.AddOptions<AiTransportOptions>().Bind(configuration.GetSection("ArtificialIntelligence:Transport")).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<AiKeyRing>();
        services.AddSingleton<IAiSecretProtector, AesGcmAiSecretProtector>();
        services.AddSingleton<IAiChangeFingerprint, HmacAiChangeFingerprint>();
        services.AddSingleton<IAiBusinessInformationFingerprint, HmacAiBusinessInformationFingerprint>();
        // I17: a copy whose ring does not match the control values in the database is not ready.
        services.AddSingleton<IAiKeyRingControl, HmacAiKeyRingControl>();
        services.AddScoped<IAiKeyRingControlRepository, AiKeyRingControlRepository>();
        // I17, review: one verdict for the readiness, the worker's claim, the channels' availability and every acceptance.
        services.AddSingleton<AiKeyRingReadiness>();
        services.AddSingleton<IAiKeyRingReadiness>(provider => provider.GetRequiredService<AiKeyRingReadiness>());
        services.AddSingleton<AiKeyRingHealthCheck>();
        services.AddHealthChecks().AddCheck<AiKeyRingHealthCheck>(AiKeyRingHealthCheck.Name);
        services.AddScoped<IAiBusinessInformationRepository, AiBusinessInformationRepository>();
        services.AddScoped<IAiBusinessInformationReader, AiBusinessInformationReader>();
        services.AddScoped<IAiConnectionRepository, AiConnectionRepository>();
        services.AddScoped<IAiConnectionCheckRepository, AiConnectionCheckRepository>();
        services.AddScoped<IAiConnectionCheckReader, AiConnectionCheckReader>();
        services.AddScoped<AiConnectionReader>();
        services.AddScoped<IAiConnectionReader>(provider => provider.GetRequiredService<AiConnectionReader>());
        services.AddScoped<IAiConnectionMetadataReader>(provider => provider.GetRequiredService<AiConnectionReader>());
        services.AddSingleton<IAiBusinessInformationCache, AiBusinessInformationCache>();
        services.AddSingleton<IAiConnectionCache, AiConnectionCache>();
        services.AddScoped<AiConnectionCache.SavedModelsReader>();
        services.AddSingleton<IAiModelTariffCache, AiModelTariffCache>();
        services.AddScoped<AiModelTariffCache.TariffsReader>();
        services.AddScoped<IAiUsageReader, AiUsageReader>();
        ConfigureClient(services.AddHttpClient<IAiProjectCosts, AiProjectCosts>(client => client.MaxResponseContentBufferSize = 4096));
        services.AddScoped<IAiUsageRepository, AiUsageRepository>();
        services.AddAiAssistantProvidersAndProtection();
        services.AddScoped<IAiAssistantRepository, AiAssistantRepository>();
        services.AddScoped<IAiAssistantReader, AiAssistantReader>();
        services.AddOptions<AiAssistantOptions>().Bind(configuration.GetSection("ArtificialIntelligence:Assistant"))
            .Validate(options => options.IsValid(), "Configure valid assistant pilot limits and explicitly qualified model profiles.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<AiAssistantOptions>>().Value.Limits);
        services.AddSingleton<IReadOnlyCollection<AiAssistantModelProfile>>(provider => provider.GetRequiredService<IOptions<AiAssistantOptions>>().Value.ModelProfiles);
        services.AddSingleton<IReadOnlyCollection<AiAssistantAudioModelProfile>>(provider => provider.GetRequiredService<IOptions<AiAssistantOptions>>().Value.AudioModelProfiles);
        services.AddSingleton<IReadOnlyCollection<AiAssistantDocumentModelProfile>>(provider => provider.GetRequiredService<IOptions<AiAssistantOptions>>().Value.DocumentModelProfiles);
        services.AddSingleton<ILiveNoticeTypeSource, AiTurnNoticeSource>();
        services.AddSingleton<AiTurnSignals>();
        services.AddSingleton<IDispatchSignalReceiver>(provider => provider.GetRequiredService<AiTurnSignals>());
        services.AddScoped<ISaveChangesInterceptor, AiTurnSignalInterceptor>();
        services.AddSingleton<AiAssistantCoordinator>();
        services.AddSingleton<AiAssistantTelemetry>();
        services.AddSingleton<AiAssistantTurnRunner>();
        services.AddSingleton<IAiAssistantTurnRunner>(provider => provider.GetRequiredService<AiAssistantTurnRunner>());
        services.AddSingleton<AiAssistantRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, AiAssistantRetentionJob>(
            provider => provider.GetRequiredService<AiAssistantRetentionJob>()));
        AddAssistantQueue(services, configuration);
        // I10: the assistant's traces, with the context each turn keeps, beside its meters.
        services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter("ArquitecturaBase.AiAssistant", "ArquitecturaBase.AiAssistant.Maintenance", "ArquitecturaBase.AiAssistant.Application"))
            .WithTracing(tracing => tracing.AddSource(AiAssistantTracing.SourceName));
        services.AddSingleton<LlmHttpTransport>();
        services.AddSingleton<ILlmClient, LlmClient>();
        services.AddOptions<GooglePlacesOptions>().Bind(configuration.GetSection("ArtificialIntelligence:GooglePlaces")).ValidateDataAnnotations().ValidateOnStart();
        ConfigureClient(services.AddHttpClient(GooglePlacesHttpClientName, client => client.Timeout = Timeout.InfiniteTimeSpan));
        services.AddSingleton<IBusinessPlacesClient>(provider => new GooglePlacesClient(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(GooglePlacesHttpClientName),
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<GooglePlacesOptions>>()));
        ConfigureClient(services.AddHttpClient<ILlmProviderClient, OpenAiResponsesClient>(OpenAiHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.openai.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        ConfigureClient(services.AddHttpClient<ILlmProviderClient, AnthropicMessagesClient>(AnthropicHttpClientName,
            client => { client.BaseAddress = new Uri("https://api.anthropic.com/"); client.Timeout = Timeout.InfiniteTimeSpan; }));
        // ADR 0046: the catalogs of the other providers; the Chat Completions ones share the assistant's fixed and public-only clients.
        ConfigureClient(services.AddHttpClient<ILlmProviderClient, GeminiModelsClient>(GeminiHttpClientName,
            client => { client.BaseAddress = AiProviderDestinations.Gemini; client.Timeout = Timeout.InfiniteTimeSpan; }));
        foreach (var provider in new[] { AiProvider.DeepSeek, AiProvider.AlibabaModelStudio, AiProvider.OpenAICompatible, AiProvider.OpenRouter })
            services.AddSingleton<ILlmProviderClient>(services => new ChatCompletionsModelsClient(provider,
                services.GetRequiredService<IHttpClientFactory>(), services.GetRequiredService<LlmHttpTransport>()));
        return services;
    }
    /// <summary>
    /// ADR 0039: cada turno aceptado trae su aviso, y su cierre a su hora va programado. Con el asistente apagado en segundo plano (los
    /// tests, que avanzan el coordinador a mano) no hay handlers ni cola, y los avisos no van a ninguna.
    /// </summary>
    private static void AddAssistantQueue(IServiceCollection services, IConfiguration configuration)
    {
        var assistant = configuration.GetSection("ArtificialIntelligence:Assistant").Get<AiAssistantOptions>() ?? new AiAssistantOptions();
        var consume = assistant.ProcessInBackground;
        services.AddDispatch<AiAssistantTurnPending, AiAssistantTurnPendingHandler>(AssistantQueue, consume,
            static (handler, message, ct) => handler.HandleAsync(message, ct), capacity: assistant.Limits.RunningCapacity);
        services.AddNotification<AiAssistantTurnDue, AiAssistantTurnDueHandler>("ai-assistant-due", consume,
            static (handler, message, ct) => handler.HandleAsync(message, ct));
        if (!consume)
        {
            return;
        }

        services.AddHostedService<AiAssistantStartup>();
    }

    private static void ConfigureClient(IHttpClientBuilder client) => client.RemoveAllLoggers().RemoveAllResilienceHandlers()
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
}
