using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;
namespace ArquitecturaBase.ArchitectureTests.Modules.WhatsApp;

/// <summary>
/// Aporte del módulo WhatsApp a TransactionBoundaryTests: claves de lock, excepción justificada a ExecuteUpdate y puertos de lectura de capacidades.
/// </summary>
internal sealed class WhatsAppTransactionContribution : IModuleArchitectureContribution
{
    private const string WhatsAppLockKeys = "ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.WhatsAppLockKeys";

    private const string WhatsAppMessageRetentionRepository =
        "ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Repositories.WhatsAppMessageRetentionRepository";

    public IReadOnlyCollection<Type> CapabilityReadPorts =>
        [typeof(IWhatsAppAssistantReader), typeof(IWhatsAppAssistantAgentReader), typeof(IWhatsAppAssistantHistoryReader), typeof(IWhatsAppSupportAccessReader),
            // AB-338, E4: the load's read and proposal read the load, the names of its files and what Formularios makes of it, without saving.
            typeof(IWhatsAppConversationalLoadReader), typeof(IWhatsAppReceivedDocumentReader),
            typeof(ArquitecturaBase.Application.Interfaces.Channels.IStructuredConversationProposalSource)];

    // AB-352, T15: AccessPolicy usa la fuente que CapabilityPolicy selecciona entre las capacidades instaladas.
    public IReadOnlyCollection<(string Owner, string Property, Type Dependency)> ExposedDependencies =>
        [(WhatsAppServices + "WhatsAppAssistantCapabilityPolicy", "PersonalReads",
            typeof(ArquitecturaBase.Application.Interfaces.Channels.IAssistantPersonalReadSource))];

    public IReadOnlyCollection<string> LockOwners => [WhatsAppLockKeys];

    public IReadOnlyDictionary<string, string> WritesWithoutRevision { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["MeWhatsAppController.ConfirmPhoneLink"] = "Lo confirma un código, no edita un borrador.",
        ["WhatsAppChatsController.Read"] = "Sólo avanza hasta el último mensaje leído (ThroughSequence).",
    };

    // R8 (ResourceLockKeyTests).
    private const string WhatsAppServices = "ArquitecturaBase.Application.Modules.WhatsApp.Services.";

    public IReadOnlyDictionary<string, string> GlobalLocks { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["whatsapp-settings:main"] = "Configuración › WhatsApp es una sola fila, también en su primer guardado (RC3-A).",
        ["whatsapp-assistant-agent:main"] = "El agente principal es uno solo, también en su primer guardado.",
    };

    public IReadOnlyCollection<string> GlobalLockUseCases { get; } =
    [
        .. GlobalLockUse.Of("whatsapp-settings:main", WhatsAppServices, "WhatsAppSettingsService.UpdateAsync"),
        .. GlobalLockUse.Of("whatsapp-assistant-agent:main", WhatsAppServices, "WhatsAppAssistantAgentService.UpdateAsync"),
        // Lo que responde el asistente gasta del presupuesto de IA de la instalación.
        .. GlobalLockUse.Of("ai-assistant-budget:installation", WhatsAppServices,
            "WhatsAppAssistantAgentTestService.StartAsync", "WhatsAppAssistantDispatchService.CompleteAsync",
            "WhatsAppAssistantDispatchService.PrepareAsync", "WhatsAppAssistantService.RequestAsync", "WhatsAppChatModeService.ChangeAsync"),
        .. GlobalLockUse.Of("ai-connection:installation", WhatsAppServices, "WhatsAppAssistantAgentTestService.StartAsync"),
        // El asistente da de alta un formulario, o anota un pedido de uno que falta.
        .. GlobalLockUse.Of("forms:definitions", WhatsAppServices, "WhatsAppAssistantAuthoringService.ProcessTapAsync"),
        .. GlobalLockUse.Of("forms:missing-requests", WhatsAppServices,
            "WhatsAppAssistantDispatchService.CompleteAsync", "WhatsAppAssistantDocumentService.ProcessTapAsync"),
    ];

    public IReadOnlyCollection<string> LockPrefixes => ["whatsapp-contact:user:", "whatsapp-contact:wa:", "whatsapp-message:", "whatsapp-flow:", "whatsapp-form-action:",
        "whatsapp-assistant-agent:"];

    // La retención vacía el texto de los mensajes viejos con ExecuteUpdate: WhatsAppMessage no es IAuditable ni
    // ISoftDeletable, así que no hay interceptor que saltear.
    public IReadOnlyCollection<string> BulkUpdateOwners => [WhatsAppMessageRetentionRepository];

    // Los dos son modelos neutrales de puertos (las ofertas de formularios del asistente y el origen de una respuesta):
    // el lector los devuelve tal cual al adaptador del canal.
    public IReadOnlyCollection<Type> ReaderOutputExceptions => [typeof(StructuredFormOfferReference), typeof(StructuredRecordOrigin)];

    // Sin límite propio, corren más de un límite ajeno (ADR 0001, enmienda del 2026-12-06):
    // - El webhook guarda el lote y, ante un 23505, lo reintenta una vez en otro scope (WhatsAppWebhookRetry).
    // - Las respuestas de Flow marcan su estado (WhatsAppFlowReplyStateService) antes y después de bajar los archivos y de la captura.
    // - El documento y la planilla del asistente se registran en la bandeja de Formularios y después se eligen o se preparan para cargar.
    // - La preparación de un documento recibido registra el rechazo en una sola rama de varias: el IL las cuenta todas.
    // - Confirmar una carga conversando (AB-338, regla 4) toma el recibo, captura en Formularios y guarda lo que volvió.
    public IReadOnlyCollection<string> StepCoordinators =>
    [
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppConversationalLoadService",
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppWebhookService",
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppFlowReplyService",
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppAssistantDocumentPolicy",
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppAssistantSpreadsheetPolicy",
        "ArquitecturaBase.Application.Modules.WhatsApp.Services.WhatsAppReceivedDocumentPreparationPolicy",
    ];

    public IReadOnlyDictionary<string, string> OneShotStartupHostedServices { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.WhatsApp.WhatsAppWebhookOffNotice"] =
                "Aviso único al arrancar cuando el webhook de WhatsApp está apagado, sin bucle ni temporizador.",
        };

    public IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.WhatsApp.WhatsAppDispatchCoordinator"] =
                "Espera corta acotada durante un despacho activo o en el drenaje de apagado del host, nunca en reposo.",
            ["ArquitecturaBase.Infrastructure.Modules.WhatsApp.WhatsAppTypingIndicator"] =
                "AB-437: una sola espera de 20 s por turno del asistente para renovar «escribiendo…» antes de los 25 s de Meta, con una lectura de la referencia; sin turno en curso no corre nada.",
        };
}
