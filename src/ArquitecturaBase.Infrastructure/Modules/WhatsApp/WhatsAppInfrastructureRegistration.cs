using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Infrastructure.Delivery;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.LiveNotices;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// WhatsApp (secciones 7, 9 y 14 del spec). El interruptor es <c>WhatsApp:PhoneNumberId</c>, como el ClientId de
/// Google: sin él queda apagado y la app arranca igual; con él, las opciones se validan al arrancar y sin el token la
/// Api no arranca. Apagado, igual se registran la disponibilidad, una cola de envío y la salud: Application nunca recibe un
/// null, y la retención de los mensajes, que es una obligación de la política de privacidad. El webhook se prende aparte,
/// con sus dos secretos. Program.cs lo llama en el bloque del módulo (ADR 0007), después de AddInfrastructure; el núcleo
/// no nombra nada de acá.
/// </summary>
public static class WhatsAppInfrastructureRegistration
{
    /// <summary>El nombre del HttpClient de Meta. Los tests le cambian el handler por uno que no sale a internet.</summary>
    public const string HttpClientName = "WhatsAppCloud";
    public const string FlowHttpClientName = "WhatsAppFlows";
    public const string UsageHttpClientName = "WhatsAppUsage";
    public const string ConnectionHttpClientName = "WhatsAppConnection";
    public const string ChatTemplatesHttpClientName = "WhatsAppChatTemplates";

    /// <summary>
    /// ADR 0039 (H7): cada contacto cae siempre en la misma de estas colas secuenciales, así sus avisos van de a uno y en orden; con
    /// 64, lo que un contacto espera en memoria frena a pocos otros.
    /// </summary>
    internal const int ContactPartitions = 64;
    internal const string AccessQueue = "whatsapp-access";
    internal const string FlowsQueue = "whatsapp-flows";
    internal const string FlowDeprecationsQueue = "whatsapp-flow-deprecations";
    internal const string FlowRepliesQueue = "whatsapp-flow-replies";
    internal const string InboundQueue = "whatsapp-inbound";
    internal const string OutgoingQueue = "whatsapp-outgoing";

    /// <summary>Sin un valor: dice qué clave falta, para qué sirve y cuál es la de desarrollo.</summary>
    public const string MissingPublicOriginMessage =
        "Missing Authentication:Issuer, the public origin of the web app (https://localhost:5173/ in development): the "
        + "WhatsApp webhook is on, and access actions receive public instructions pointing to that origin. Set it, or turn the webhook "
        + "off by removing WhatsApp:AppSecret and WhatsApp:VerifyToken.";

    public static IServiceCollection AddWhatsAppInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // H16: the protector of the chat content, fixed before any worker starts.
        services.AddHostedService<WhatsAppChatContentStartup>();
        services.AddSingleton<IWhatsAppSettingsCache, WhatsAppSettingsCache>();
        services.AddSingleton<IWhatsAppAssistantAgentCache, WhatsAppAssistantAgentCache>();
        services.AddScoped<IWhatsAppUsageCache, WhatsAppUsageCache>();

        // Los repositorios y el lector del módulo, siempre: los usan la retención, los servicios del módulo y el estado de
        // entrega de las invitaciones aunque WhatsApp esté apagado. Solo este registro nombra sus clases concretas
        // (PersistenceRegistrationTests).
        services.AddScoped<IWhatsAppFlowRepository, WhatsAppFlowRepository>();
        services.AddScoped<IWhatsAppFlowReader, WhatsAppFlowReader>();
        services.Replace(ServiceDescriptor.Scoped<IStructuredFormChannelStateSource, WhatsAppFormChannelStateReader>());
        services.AddSingleton<IWhatsAppFlowProtector, WhatsAppFlowProtector>();
        services.AddScoped<IWhatsAppContactRepository, WhatsAppContactRepository>();
        services.AddScoped<IWhatsAppMessageRepository, WhatsAppMessageRepository>();
        services.AddScoped<IWhatsAppAssistantReader, WhatsAppAssistantReader>();
        services.AddScoped<IWhatsAppAssistantRepository, WhatsAppAssistantRepository>();
        services.AddScoped<IWhatsAppConversationalLoadReader, WhatsAppConversationalLoadReader>();
        services.AddScoped<IWhatsAppAssistantAgentReader, WhatsAppAssistantAgentReader>();
        services.AddScoped<IWhatsAppAssistantAgentRepository, WhatsAppAssistantAgentRepository>();
        services.AddScoped<IWhatsAppSettingsReader, WhatsAppSettingsReader>();
        services.AddScoped<IWhatsAppSettingsRepository, WhatsAppSettingsRepository>();
        services.AddScoped<IWhatsAppAssistantHistoryReader, WhatsAppAssistantHistoryReader>();
        services.AddScoped<IWhatsAppAudioReader, WhatsAppAudioReader>();
        services.AddScoped<IWhatsAppOutgoingWorkloadReader, WhatsAppOutgoingWorkloadReader>();
        services.AddScoped<IWhatsAppOutgoingQueueReader, WhatsAppOutgoingQueueReader>();
        services.AddScoped<IWhatsAppAudioRepository, WhatsAppAudioRepository>();
        services.AddScoped<IWhatsAppSpreadsheetReader, WhatsAppSpreadsheetReader>();
        services.AddScoped<IWhatsAppSpreadsheetRepository, WhatsAppSpreadsheetRepository>();
        services.AddScoped<IWhatsAppReceivedDocumentReader, WhatsAppReceivedDocumentReader>();
        services.AddScoped<IWhatsAppReceivedDocumentRepository, WhatsAppReceivedDocumentRepository>();
        services.AddScoped<IWhatsAppMessageRetentionRepository, WhatsAppMessageRetentionRepository>();
        services.AddScoped<IWhatsAppMessageReader, WhatsAppMessageReader>();
        services.AddScoped<IWhatsAppChatReader, WhatsAppChatReader>();
        services.AddScoped<IWhatsAppChatLoadReader, WhatsAppChatLoadReader>();
        services.AddScoped<IWhatsAppFormRecipientReader, WhatsAppFormRecipientReader>();
        services.AddScoped<IWhatsAppContactReader, WhatsAppContactReader>();
        services.AddScoped<IWhatsAppRecordOriginReader, WhatsAppRecordOriginReader>();
        services.AddScoped<IWhatsAppFlowSessionReader, WhatsAppFlowSessionReader>();
        services.AddScoped<IWhatsAppFlowSessionRepository, WhatsAppFlowSessionRepository>();
        services.AddSingleton<IWhatsAppFlowSessionProtector, WhatsAppFlowSessionProtector>();
        services.AddSingleton<IWhatsAppFlowReplyProtector, WhatsAppFlowReplyProtector>();
        services.AddScoped<IWhatsAppConversationRepository, WhatsAppConversationRepository>();
        services.AddScoped<IWhatsAppFormActionReader, WhatsAppFormActionReader>();
        services.AddScoped<IWhatsAppFormActionRepository, WhatsAppFormActionRepository>();
        services.AddScoped<IWhatsAppSupportAccessReader, WhatsAppSupportAccessReader>();

        var section = configuration.GetSection(WhatsAppOptions.SectionName);
        services.AddOptions<WhatsAppOptions>().Bind(section);
        services.AddHttpClient<IWhatsAppConnectionClient, WhatsAppConnectionClient>(ConnectionHttpClientName, client =>
            {
                client.BaseAddress = WhatsAppCloudClient.GraphApiAddress;
                client.Timeout = TimeSpan.FromSeconds(8);
                client.MaxResponseContentBufferSize = 256 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddHttpClient<IWhatsAppChatTemplates, WhatsAppChatTemplatesClient>(ChatTemplatesHttpClientName, client =>
            {
                client.BaseAddress = WhatsAppCloudClient.GraphApiAddress;
                client.Timeout = TimeSpan.FromSeconds(8);
                client.MaxResponseContentBufferSize = 256 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();
        var enabled = !string.IsNullOrWhiteSpace(section[nameof(WhatsAppOptions.PhoneNumberId)]);

        // El webhook necesita además sus dos secretos. Con uno solo, el validador de las opciones frena el arranque.
        var webhookEnabled = enabled
            && !string.IsNullOrWhiteSpace(section[nameof(WhatsAppOptions.AppSecret)])
            && !string.IsNullOrWhiteSpace(section[nameof(WhatsAppOptions.VerifyToken)]);

        services.AddSingleton<IWhatsAppAvailability>(new WhatsAppAvailability(enabled, webhookEnabled));
        // The quota guard of Application asks it even with WhatsApp off; it only holds what this copy saw.
        services.AddSingleton<IWhatsAppCodeAddressLimiter, WhatsAppCodeAddressLimiter>();

        // Readiness y no liveness (sin el tag "live"): un reinicio automático no arregla un token vencido o sin
        // permisos. Hace falta arreglarlo en Meta o cargar otro, y recién ahí reiniciar.
        services.AddSingleton<WhatsAppHealth>();
        services.AddHealthChecks().AddCheck<WhatsAppHealthCheck>(WhatsAppHealthCheck.Name);
        // H9: what each send ended in, as the assistant counts its own; H19: its traces, with the context each row keeps.
        services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(WhatsAppMetrics.MeterName))
            .WithTracing(tracing => tracing.AddSource(WhatsAppTelemetry.SourceName));
        services.AddScoped<ISaveChangesInterceptor, WhatsAppTraceInterceptor>();
        services.AddScoped<ISaveChangesInterceptor, WhatsAppChatLiveNoticeInterceptor>();

        AddMessageRetention(services, section);

        // Los adaptadores del webhook, siempre, como los servicios de Application que los usan: son baratos y sin estado,
        // y con el webhook apagado nadie los resuelve, porque sus rutas no existen. El validador de la firma lanza en el
        // constructor sin los secretos, y eso sigue bien: ValidateOnBuild mira los constructores sin instanciarlos.
        services.AddSingleton<IWhatsAppSignatureValidator, WhatsAppSignatureValidator>();
        services.AddSingleton<IWhatsAppWebhookReader, WhatsAppWebhookReader>();
        services.AddSingleton<IWhatsAppWebhookRetry, WhatsAppWebhookRetry>();

        // Uno solo, con su propio tipo: los tests lo llaman con ProcessPendingAsync, y la vuelta de cada contacto, con sus pasos
        // (ADR 0039). Se registra siempre: sin webhook no lo llama nadie.
        services.AddSingleton<WhatsAppInboundProcessor>();
        services.AddSingleton<IWhatsAppInboundProcessor>(serviceProvider => serviceProvider.GetRequiredService<WhatsAppInboundProcessor>());

        services.AddHttpClient<IWhatsAppMediaClient, WhatsAppMediaClient>("WhatsAppMedia", client => client.BaseAddress = WhatsAppCloudClient.GraphApiAddress)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers(); // Reads retry in the existing bounded capture loop.

        if (!enabled)
        {
            services.AddSingleton<IWhatsAppSendQueue, DisabledWhatsAppSendQueue>();
            services.AddScoped<IWhatsAppFlowEnvironment, DisabledWhatsAppFlowEnvironment>();
            services.AddSingleton<IWhatsAppFlowProvider, DisabledWhatsAppFlowProvider>();
            services.AddSingleton<IWhatsAppPricingAnalyticsClient, DisabledWhatsAppPricingAnalyticsClient>();
            services.AddSingleton<IWhatsAppOutgoingProcessor, DisabledWhatsAppOutgoingProcessor>();
            services.AddSingleton<IWhatsAppAccessProcessor, DisabledWhatsAppAccessProcessor>();
            services.AddSingleton<IWhatsAppFlowProcessor, DisabledWhatsAppFlowProcessor>();
            services.AddSingleton<IWhatsAppFlowDeprecationProcessor, DisabledWhatsAppFlowDeprecationProcessor>();

            return services;
        }

        services.AddOptions<WhatsAppOptions>()
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WhatsAppOptions>, WhatsAppOptionsValidator>();

        services.AddScoped<WhatsAppSendQueue>(provider => new WhatsAppSendQueue(
            provider.GetRequiredService<IOptions<WhatsAppOptions>>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WhatsAppSendQueue>>(),
            provider.GetRequiredService<DurableMessageStore>(),
            provider.GetRequiredService<IMessageOutbox>()));
        services.AddScoped<IWhatsAppSendQueue>(serviceProvider => serviceProvider.GetRequiredService<WhatsAppSendQueue>());
        services.AddSingleton<IDurableDeliverySource<WhatsAppOutboundMessage>, WhatsAppMessageSource>();
        services.TryAddSingleton<IWhatsAppDispatchCoordinator, WhatsAppDispatchCoordinator>();
        services.AddSingleton<WhatsAppAccessProcessor>();
        services.AddSingleton<IWhatsAppAccessProcessor>(provider => provider.GetRequiredService<WhatsAppAccessProcessor>());
        AddAccessQueue(services, section);
        // ADR 0039 (MW2d): un envío de un contacto por aviso; cuándo vuelve el contacto lo dice la vuelta de Application.
        services.AddSingleton<WhatsAppOutgoingProcessor>();
        services.AddSingleton<IWhatsAppOutgoingProcessor>(provider => provider.GetRequiredService<WhatsAppOutgoingProcessor>());
        AddOutgoingQueue(services, section);

        services.AddHttpClient<IWhatsAppMediaUploadClient, WhatsAppMediaUploadClient>("WhatsAppMediaUpload",
                client => client.BaseAddress = WhatsAppCloudClient.GraphApiAddress)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers(); // The durable outgoing row owns retries; uploads never send a message.

        services.AddHttpClient<IWhatsAppCloudClient, WhatsAppCloudClient>(
                HttpClientName,
                client => client.BaseAddress = WhatsAppCloudClient.GraphApiAddress)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })

            // Sin los logs por defecto del HttpClient: en Trace, el de los encabezados tapa el token en el texto
            // ("Authorization: *") pero lo deja entero en el estado estructurado, que un exportador de logs manda
            // tal cual. El resultado de cada envío lo registra la cola, con el número enmascarado.
            .RemoveAllLoggers()

            // La resiliencia estándar reintenta los 5xx y los timeouts, y un POST a Meta reintentado puede llegar dos
            // veces: este cliente la usa sin reintentos para los métodos que no son seguros, con sus timeouts y su
            // circuit breaker. Los reintentos los hace la cola. ServiceDefaults no le pone ninguna (N18).
            .RemoveAllResilienceHandlers()
            .AddStandardResilienceHandler(resilience => resilience.Retry.DisableForUnsafeHttpMethods());

        services.AddSingleton<WhatsAppFlowProcessor>();
        services.AddSingleton<IWhatsAppFlowProcessor>(provider => provider.GetRequiredService<WhatsAppFlowProcessor>());
        services.AddSingleton<WhatsAppFlowDeprecationProcessor>();
        services.AddSingleton<IWhatsAppFlowDeprecationProcessor>(provider => provider.GetRequiredService<WhatsAppFlowDeprecationProcessor>());
        AddFlowQueues(services, section);
        services.AddScoped<IWhatsAppFlowEnvironment, WhatsAppFlowEnvironment>();
        services.AddHttpClient<IWhatsAppFlowProvider, WhatsAppFlowClient>(FlowHttpClientName,
                client => client.BaseAddress = WhatsAppCloudClient.GraphApiAddress)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers()
            .AddStandardResilienceHandler(resilience => resilience.Retry.DisableForUnsafeHttpMethods());

        // Consumo (T7): one read when the screen opens, with its own deadline and no retries; if Meta does not answer, the screen says so.
        services.AddSingleton<WhatsAppPricingAnalyticsSlots>();
        services.AddHttpClient<IWhatsAppPricingAnalyticsClient, WhatsAppPricingAnalyticsClient>(UsageHttpClientName,
                client => client.BaseAddress = WhatsAppCloudClient.GraphApiAddress)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();

        AddWebhook(services, section, webhookEnabled);

        return services;
    }

    /// <summary>
    /// La retención de los mensajes (sección 6.5 del spec). Se registra siempre, esté WhatsApp prendido o no: la tabla
    /// puede tener mensajes de antes de apagarlo, y la política de privacidad promete borrarles el texto igual. Sus
    /// opciones se validan al arrancar sin depender de las de WhatsApp, que solo existen con WhatsApp prendido.
    /// </summary>
    private static void AddMessageRetention(IServiceCollection services, IConfigurationSection section)
    {
        services.AddOptions<WhatsAppMessageRetentionOptions>()
            .Bind(section);

        // Uno solo, con su propio tipo, como el procesador: los tests lo llaman con ClearExpiredTextsAsync y Hangfire lo corre
        // todos los días (MW6). El plazo se lee de Configuración › WhatsApp en cada corrida (RC3-A).
        services.AddSingleton<WhatsAppMessageRetentionService>();
        services.AddSingleton<WhatsAppMessageRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, WhatsAppMessageRetentionJob>(
            serviceProvider => serviceProvider.GetRequiredService<WhatsAppMessageRetentionJob>()));
    }

    private static void AddAccessQueue(IServiceCollection services, IConfigurationSection section)
    {
        if (!section.GetValue(nameof(WhatsAppOptions.ProcessAccessInBackground), true))
        {
            return;
        }

        services.AddHostedService<WhatsAppAccessStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<WhatsAppAccessPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppAccessRoundService>();
            wolverine.LocalQueue(AccessQueue).Sequential();
            wolverine.PublishMessage<WhatsAppAccessPending>().ToLocalQueue(AccessQueue);
        });
    }

    /// <summary>
    /// ADR 0039 (MW2d): la salida de un contacto corre cuando llega su aviso, en la partición del contacto, de a uno, como la entrada.
    /// Con la salida apagada en segundo plano (los tests, que avanzan a mano) no hay handler ni particiones, y el aviso no va a ninguna
    /// cola.
    /// </summary>
    private static void AddOutgoingQueue(IServiceCollection services, IConfigurationSection section)
    {
        if (!section.GetValue(nameof(WhatsAppOptions.ProcessOutgoingInBackground), true))
        {
            return;
        }

        services.AddHostedService<WhatsAppOutgoingStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<WhatsAppOutgoingPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppOutgoingRoundService>();
            wolverine.MessagePartitioning.PublishToPartitionedLocalMessaging(OutgoingQueue, ContactPartitions, topology =>
            {
                topology.Message<WhatsAppOutgoingPending>();
                topology.GroupBy<WhatsAppOutgoingPending>(message => message.ContactId.ToString("N"));
                topology.ConfigureQueues(queue => queue.UseDurableInbox().Sequential());
            });
        });
    }

    private static void AddFlowQueues(IServiceCollection services, IConfigurationSection section)
    {
        if (!section.GetValue(nameof(WhatsAppOptions.ProcessFlowsInBackground), true))
        {
            return;
        }

        services.AddHostedService<WhatsAppFlowStartup>();
        services.AddHostedService<WhatsAppFlowDeprecationStartup>();
        services.ConfigureWolverine(wolverine =>
        {
            wolverine.Discovery.IncludeType<WhatsAppFlowsPendingHandler>();
            wolverine.Discovery.IncludeType<WhatsAppFlowDeprecationsPendingHandler>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppFlowRoundService>();
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppFlowDeprecationRoundService>();
            wolverine.LocalQueue(FlowsQueue).Sequential();
            wolverine.PublishMessage<WhatsAppFlowsPending>().ToLocalQueue(FlowsQueue);
            wolverine.LocalQueue(FlowDeprecationsQueue).Sequential();
            wolverine.PublishMessage<WhatsAppFlowDeprecationsPending>().ToLocalQueue(FlowDeprecationsQueue);
        });
    }

    /// <summary>
    /// El webhook (sección 7 del spec). Sin sus dos secretos, la Api no mapea sus rutas y avisa al arrancar qué falta;
    /// sin ninguno de los dos es lo esperado hasta que se configura el túnel, así que no es un error. Con el webhook
    /// llegan los mensajes, y con ellos el procesador que los contesta. Sus adaptadores se registran siempre (arriba).
    /// </summary>
    private static void AddWebhook(IServiceCollection services, IConfigurationSection section, bool webhookEnabled)
    {
        if (!webhookEnabled)
        {
            services.AddHostedService<WhatsAppWebhookOffNotice>();

            return;
        }

        // Las acciones de acceso reciben botones públicos a la web, y la dirección de la web es el origen público. Sin él, el primer mensaje
        // fallaría recién al contestarlo: mejor que la Api no arranque y diga qué falta.
        services.AddOptions<WhatsAppOptions>()
            .Validate<IPublicOrigin>((_, publicOrigin) => publicOrigin.Value is not null, MissingPublicOriginMessage);

        // ADR 0039: la entrada de un contacto corre cuando llega su aviso, en la partición del contacto, de a uno. Con la entrada
        // apagada en segundo plano (los tests, que avanzan a mano) no hay handler ni particiones, y el aviso no va a ninguna cola.
        if (section.GetValue(nameof(WhatsAppOptions.ProcessInboundInBackground), true))
        {
            services.AddHostedService<WhatsAppInboundStartup>();
            services.ConfigureWolverine(wolverine =>
            {
                wolverine.Discovery.IncludeType<WhatsAppInboundPendingHandler>();
                wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppInboundRoundService>();
                wolverine.MessagePartitioning.PublishToPartitionedLocalMessaging(InboundQueue, ContactPartitions, topology =>
                {
                    topology.Message<WhatsAppInboundPending>();
                    topology.GroupBy<WhatsAppInboundPending>(message => message.ContactId.ToString("N"));
                    topology.ConfigureQueues(queue => queue.UseDurableInbox().Sequential());
                });
            });
        }

        // ADR 0039: las respuestas de Flow se procesan cuando llega su aviso, que el webhook guarda con ellas, y al arrancar, si
        // quedó alguna pendiente (MW2a). Con los Flows apagados en segundo plano (los tests, que avanzan a mano) no hay handler y el
        // aviso no va a ninguna cola.
        if (section.GetValue(nameof(WhatsAppOptions.ProcessFlowsInBackground), true))
        {
            services.AddHostedService<WhatsAppFlowRepliesStartup>();
            services.ConfigureWolverine(wolverine =>
            {
                wolverine.Discovery.IncludeType<WhatsAppFlowRepliesPendingHandler>();

                // La implementación es interna: el código de Wolverine la pide al scope del mensaje en lugar de armarla.
                wolverine.CodeGeneration.AlwaysUseServiceLocationFor<IWhatsAppFlowReplyRoundService>();

                // De a uno: dos vueltas a la vez tomarían las mismas respuestas vencidas.
                wolverine.LocalQueue(FlowRepliesQueue).Sequential();
                wolverine.PublishMessage<WhatsAppFlowRepliesPending>().ToLocalQueue(FlowRepliesQueue);
            });
        }
    }
}
