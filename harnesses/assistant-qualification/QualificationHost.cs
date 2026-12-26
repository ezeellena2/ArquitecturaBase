using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AssistantQualification;

internal static partial class QualificationHost
{
    static partial void AddSupportModule(HostApplicationBuilder builder);
    static partial void AddSupportOverrides(Dictionary<string, string?> overrides);
    static partial void AddAgentDataModule(HostApplicationBuilder builder);
    // Public metadata from Api.csproj; this is NOT a key. Never list the secret store.
    private const string ApiUserSecretsId = "4f8d2c1a-9b3e-4d7f-a6c5-2e1b8f9d0a47";
    // Isolated STT candidates: the WhatsApp Ogg/Wav one already evaluated and, for IA4, a separate one for what the browser records
    // in Home (the format is never inherited from another profile). Neither is a production declaration.
    internal static readonly AiAssistantAudioModelProfile[] AudioProfiles =
    [
        new(AiProvider.OpenAI, "gpt-transcribe", "openai-stt-candidate", 1, ["audio/ogg", "audio/wav"], 25000000),
        new(AiProvider.OpenAI, "gpt-transcribe", "openai-stt-browser-candidate", 1, ["audio/webm", "audio/mp4"], 1000000),
    ];
    // The isolated ReadDocument candidate (document-reading): the saved connection's model reading a PDF, a JPEG or a PNG within the
    // attachment's limits, with the low reasoning effort the plan asks for when the model takes one (the conversation client already
    // treats it as a reasoning model; the first real call confirms the provider accepts it). Not a production declaration.
    internal static readonly AiAssistantDocumentModelProfile[] DocumentProfiles =
    [
        new(AiProvider.OpenAI, "gpt-6.1-sol", "openai-document-candidate", 1, ["application/pdf", "image/jpeg", "image/png"],
            StructuredAttachmentLimits.MaximumBytes, StructuredAttachmentLimits.MaximumPages) { SupportsReasoningEffort = true },
    ];

    // The text candidate every set uses and, for channel-agent (Casos del asistente), its next version qualified to draft: only with it does
    // the engine offer whatsapp.draft-reply (ADR 0021, point 8). Each host declares one, so the other sets keep sealing version 1.
    internal static readonly AiAssistantModelProfile TextProfile = new(AiProvider.OpenAI, "gpt-6.1-sol", 131072, true, true)
        { Id = "gpt-6.1-sol-candidate-1", Version = 1 };
    internal static readonly AiAssistantModelProfile DraftingProfile = TextProfile with { Version = 2, QualifiedToDraft = true };
    internal static AiAssistantModelProfile[] ModelProfiles(bool drafting) => [drafting ? DraftingProfile : TextProfile];

    public static IHost Build(QualificationSettings settings, bool drafting = false, bool conversation = false)
    {
        // This method is called only after an explicit --live and isolation checks.
        // No ApiFactory, Api Program, AppHost, web listener or InitializeDatabaseAsync.
        var shared = PublicConfiguration(settings.RepositoryRoot)
            .AddUserSecrets(ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();
        var sourceServices = new ServiceCollection();
        sourceServices.AddLogging(logging => logging.ClearProviders());
        sourceServices.AddSingleton(TimeProvider.System);
        sourceServices.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(settings.SourceConnectionString)
            .UseOpenIddict<Guid>().UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        // Registers the actual internal reader through its public owning registration.
        // This provider is never started; only its IAiConnectionReader is resolved by the bridge.
        sourceServices.AddArtificialIntelligenceInfrastructure(shared);
        var source = new SourceConnectionServices(sourceServices.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true, ValidateOnBuild = false,
        }));
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            EnvironmentName = "Testing", ApplicationName = "AssistantQualification",
            ContentRootPath = settings.RepositoryRoot, Args = [],
        });
        builder.Logging.ClearProviders();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddConfiguration(shared).AddInMemoryCollection(RuntimeOverrides(settings));
        builder.AddRedisCaching();
        ArquitecturaBase.Application.DependencyInjection.AddApplication(builder.Services);
        ArquitecturaBase.Infrastructure.DependencyInjection.AddInfrastructure(builder.Services, builder.Configuration, builder.Environment);
        builder.Services.AddArtificialIntelligenceApplication().AddArtificialIntelligenceInfrastructure(builder.Configuration);
        builder.Services.AddBusinessFormsApplication().AddBusinessFormsInfrastructure();
        builder.Services.AddWhatsAppApplication().AddWhatsAppInfrastructure(builder.Configuration);
        AddSupportModule(builder);
        // channel-agent only: the business data source, so Inicio and the other sets keep offering what they were qualified with.
        if (drafting) AddAgentDataModule(builder);
        // channel-form-load only: a neutral channel that carries the conversation, as the app's tests register it, so «Reporte de incidencia»
        // publishes only conversing.
        if (conversation) builder.Services.AddScoped<IStructuredConversationChannel, QualificationConversationChannel>();
        // channel-form-load and channel-agent: WhatsApp said configured, so the dispatch prepares the turn of a reachable person. Every transport
        // stays the disabled one registered without WhatsApp:PhoneNumberId.
        if (conversation || drafting) builder.Services.Replace(ServiceDescriptor.Singleton<IWhatsAppAvailability>(new QualificationReachableWhatsApp()));
        QualificationDataProtection.Configure(builder.Services, settings);
        // The hypothesis is local to this isolated host. It is never a production qualification declaration.
        builder.Services.PostConfigure<AiAssistantOptions>(options =>
        {
            options.ProcessInBackground = true;
            options.ModelProfiles = ModelProfiles(drafting);
            options.AudioModelProfiles = [..AudioProfiles];
            options.DocumentModelProfiles = [..DocumentProfiles];
            options.Limits = new AiAssistantLimits();
        });
        builder.Services.AddSingleton<SourceConnectionServices>(_ => source);
        builder.Services.RemoveAll<IAiConnectionReader>();
        builder.Services.AddScoped<IAiConnectionReader, ReadOnlyAiConnectionReader>();
        builder.Services.AddScoped<QualificationCurrentUser>();
        builder.Services.Replace(ServiceDescriptor.Scoped<ICurrentUser>(provider => provider.GetRequiredService<QualificationCurrentUser>()));
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<QualificationMeasurements>();
        builder.Services.AddScoped<SafeRunLedger>();
        builder.Services.AddScoped<QualificationSeed>();
        builder.Services.AddScoped<HomeRunner>();
        builder.Services.AddScoped<ChannelRunner>();
        builder.Services.AddScoped<AudioRunner>();
        builder.Services.AddScoped<DocumentRunner>();
        builder.Services.AddScoped<FormsDocumentRunner>();
        builder.Services.AddScoped<QualificationFormSeed>();
        builder.Services.AddScoped<QualificationAuthoringSeed>();
        builder.Services.AddScoped<QualificationAgentSeed>();
        builder.Services.AddScoped<QualificationDocumentSeed>();
        builder.Services.AddScoped<QualificationSupportSeed>();
        builder.Services.AddScoped<QualificationAgentTurnSeed>();
        builder.Services.AddScoped<AgentRunner>();
        builder.Services.AddScoped<SupportRequestRunner>();
        builder.Services.AddScoped<QualificationFormLoadSeed>();
        builder.Services.AddScoped<FormLoadRunner>();
        builder.Services.RemoveAll<IPrivateFileStore>();
        builder.Services.AddSingleton<IPrivateFileStore>(_ => new QualificationPrivateFiles(Path.Combine(settings.OutputDirectory, "private-audio")));
        builder.Services.AddSingleton<QualificationUpdates>();
        builder.Services.AddScoped<StatusRunner>();
        builder.Services.AddScoped<SafeTurnMetadata>();
        // Leave the real AI hosted worker + retention worker registered. Do not resolve the internal coordinator.
        return builder.Build();
    }

    // H16: the app encrypts the WhatsApp chat content with a protector it fixes when the host starts, in the StartingAsync of
    // `WhatsAppChatContentStartup` (internal to Infrastructure). The harness writes and reads its fixture before host.StartAsync, so it
    // runs that same step of the host's own service first; the start later finds the protector fixed. A renamed service stops here.
    internal static async Task FixChatContentProtectorAsync(IHost host, CancellationToken ct)
    {
        var startup = host.Services.GetServices<IHostedService>().OfType<IHostedLifecycleService>()
            .SingleOrDefault(service => service.GetType().Name == "WhatsAppChatContentStartup")
            ?? throw new InvalidOperationException("Qualification host has no chat content startup.");
        await startup.StartingAsync(ct);
    }

    internal static ConfigurationBuilder PublicConfiguration(string repositoryRoot)
    {
        var configuration = new ConfigurationBuilder();
        configuration.AddJsonFile(Path.Combine(repositoryRoot,"src/ArquitecturaBase.Api/appsettings.json"),optional:false)
            .AddJsonFile(Path.Combine(repositoryRoot,"src/ArquitecturaBase.Api/appsettings.Development.json"),optional:false);
        return configuration;
    }

    internal static Dictionary<string,string?> RuntimeOverrides(QualificationSettings settings)
    {
        var overrides = new Dictionary<string, string?>
        {
            ["ConnectionStrings:appdb"] = settings.EvaluationConnectionString,
            ["ConnectionStrings:cache"] = settings.RedisConnectionString,
            ["ConnectionStrings:rabbitmq"] = settings.RabbitMqConnectionString,
            ["Messaging:Origin"] = settings.Origin.ToString("D"),
            ["ArtificialIntelligence:Assistant:ProcessInBackground"] = "true",
            ["Caching:KeyPrefix"] = "AssistantQualification:" + settings.RunId,
            ["Authentication:Issuer"] = "https://qualification.example.invalid",
            ["Seed:AdminEmail"] = "unused-admin@example.invalid",
            ["Email:Delivery"] = "PickupDirectory",
            ["Email:PickupDirectory"] = Path.Combine(settings.OutputDirectory, "mail-unused"),
            ["FileStorage:Enabled"] = "false",
            ["WhatsApp:PhoneNumberId"] = "",
            ["BusinessForms:PublicationWorker:ProcessInBackground"] = "false",
            ["BusinessForms:ActionWorker:ProcessInBackground"] = "false",
        };
        AddSupportOverrides(overrides);
        return overrides;
    }
}
