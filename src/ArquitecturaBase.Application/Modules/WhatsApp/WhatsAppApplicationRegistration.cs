using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Configuration;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.WhatsApp;

/// <summary>
/// Lo de Application del módulo WhatsApp (ADR 0007): sus opciones, sus helpers, sus servicios y sus validadores.
/// Program.cs lo llama en el bloque del módulo, después de AddApplication; el núcleo no nombra nada de acá. Se registra
/// entero aunque WhatsApp esté apagado: el núcleo resuelve algunas piezas también apagado (PhoneNumberLinker avisa al
/// participante de WhatsApp, que suelta el contacto del chat, y el canal de invitación responde que WhatsApp no está
/// disponible), y PUT y DELETE /api/me/whatsapp existen siempre. Lo que necesita WhatsApp prendido lo cortan las rutas
/// condicionales.
/// </summary>
public static class WhatsAppApplicationRegistration
{
    public static IServiceCollection AddWhatsAppApplication(this IServiceCollection services)
    {
        services.AddOptions<WhatsAppLoginOptions>()
            .BindConfiguration(WhatsAppLoginOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // El canal telefónico del módulo reemplaza al apagado del núcleo (TryAdd allá, Replace acá: vale en cualquier
        // orden). Con scope: lee los países de Configuración › WhatsApp en cada uso (RC3-A).
        services.Replace(ServiceDescriptor.Scoped<IPhoneChannel, WhatsAppPhoneChannel>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, WhatsAppClientCapabilitySource>());
        services.AddScoped<IWhatsAppSettingsService, WhatsAppSettingsService>();
        services.AddScoped<IWhatsAppConnectionService, WhatsAppConnectionService>();
        services.AddScoped<IWhatsAppUsageService, WhatsAppUsageService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantPersonalReadGuard, WhatsAppAssistantPersonalReadGuard>());
        // Con scope: lee el contacto de la operación y publica con el outbox de la unidad de trabajo del cierre (ADR 0039).
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantOperationCompletionSignal, WhatsAppAssistantOperationCompletionSignal>());

        // Compilación local de formularios; disponible sin transporte, sin efectos externos ni aceptación durable.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredFormChannel, WhatsAppStructuredFormChannel>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredFormRetirementSignal, WhatsAppFormRetirementSignal>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredRecordOriginSource, WhatsAppStructuredRecordOriginSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredRecordActionChannel, WhatsAppStructuredRecordActionChannel>());
        // La carga conversacional (AB-338, E6): con la calificación en vivo en verde, WhatsApp lleva la conversación de los
        // formularios (regla 8) y el servidor declara `form-conversation`.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStructuredConversationChannel, WhatsAppConversationChannel>());
        services.AddScoped<IWhatsAppFormActionService, WhatsAppFormActionService>();
        services.AddScoped<WhatsAppFormActionPolicy>();
        services.AddScoped<WhatsAppFormActionReplyPolicy>();
        services.AddScoped<IWhatsAppFormActionReplyService, WhatsAppFormActionReplyService>();
        services.AddScoped<IWhatsAppFlowLocationService, WhatsAppFlowLocationService>();
        services.AddScoped<WhatsAppManualSendGuard>();
        services.AddScoped<WhatsAppOutgoingSendGuard>();
        services.AddScoped<WhatsAppSharedContentGuard>();
        services.AddScoped<WhatsAppFlowLostReplyPolicy>();
        services.AddScoped<WhatsAppAssistantPresentationPolicy>();
        services.AddScoped<WhatsAppAssistantCapabilityPolicy>();
        services.AddScoped<WhatsAppAssistantAccessPolicy>();
        services.AddScoped<WhatsAppAssistantSuggestionPolicy>();
        services.AddScoped<WhatsAppAssistantAcceptancePolicy>();
        services.AddScoped<WhatsAppAssistantAutomaticPolicy>();
        services.AddScoped<WhatsAppAssistantOfferCapacityPolicy>();
        services.AddScoped<WhatsAppAssistantTerminalPolicy>();
        services.AddScoped<WhatsAppAssistantAuthoringPolicy>();
        services.AddScoped<IWhatsAppAssistantAuthoringService, WhatsAppAssistantAuthoringService>();
        services.AddScoped<WhatsAppAssistantSupportPolicy>();
        services.AddScoped<IWhatsAppAssistantSupportService, WhatsAppAssistantSupportService>();
        // AB-338: the load in course of a conversation and the steps that confirm it.
        services.AddScoped<WhatsAppConversationalLoadReplyPolicy>();
        services.AddScoped<WhatsAppConversationalLoadFilePolicy>();
        services.AddScoped<WhatsAppConversationalLoadPolicy>();
        services.AddScoped<IWhatsAppConversationalLoadStateService, WhatsAppConversationalLoadStateService>();
        services.AddScoped<IWhatsAppConversationalLoadMaintenanceService, WhatsAppConversationalLoadMaintenanceService>();
        services.AddScoped<IWhatsAppConversationalLoadService, WhatsAppConversationalLoadService>();
        services.AddScoped<WhatsAppConversationalLoadReadingPolicy>();
        services.AddScoped<WhatsAppConversationalLoadOutcomePolicy>();
        services.AddScoped<WhatsAppConversationalLoadTurnPolicy>();
        services.AddScoped<WhatsAppAssistantDocumentPolicy>();
        services.AddScoped<WhatsAppAssistantDocumentTapPolicy>();
        services.AddScoped<WhatsAppAssistantSpreadsheetPolicy>();
        services.AddScoped<WhatsAppAssistantLoadAcceptancePolicy>();
        services.AddScoped<IWhatsAppAssistantDocumentService, WhatsAppAssistantDocumentService>();
        services.AddScoped<IWhatsAppAssistantService, WhatsAppAssistantService>();
        services.AddScoped<WhatsAppAssistantAgentReadPolicy>();
        services.AddScoped<IWhatsAppAssistantAgentService, WhatsAppAssistantAgentService>();
        services.AddScoped<WhatsAppAssistantHandoffPolicy>();
        services.AddScoped<WhatsAppAssistantCannotHelpPolicy>();
        services.AddScoped<WhatsAppAssistantReplyPolicy>();
        services.AddScoped<WhatsAppAssistantCaseTapPolicy>();
        services.AddScoped<WhatsAppAssistantAgentTestPolicy>();
        services.AddScoped<IWhatsAppAssistantAgentTestService, WhatsAppAssistantAgentTestService>();
        services.AddScoped<WhatsAppAssistantNewMessagePolicy>();
        services.AddScoped<WhatsAppAssistantTurnContextPolicy>();
        services.AddScoped<WhatsAppConversationalLoadOpeningPolicy>();
        services.AddScoped<WhatsAppAssistantCapturedTurnPolicy>();
        services.AddScoped<WhatsAppAssistantTurnGuardPolicy>();
        services.AddScoped<WhatsAppAssistantWaitingTurnPolicy>();
        services.AddScoped<WhatsAppAssistantChoicePolicy>();
        services.AddScoped<WhatsAppAssistantTurnOpeningPolicy>();
        services.AddScoped<WhatsAppAssistantServerAnswerPolicy>();
        services.AddScoped<WhatsAppAssistantOutcomePreparationPolicy>();
        services.AddScoped<WhatsAppAssistantTurnClosingPolicy>();
        services.AddScoped<WhatsAppAssistantTerminalTurnPolicy>();
        services.AddScoped<WhatsAppAssistantOfferTurnPolicy>();
        services.AddScoped<WhatsAppConversationalLoadApplyPolicy>();
        services.AddScoped<WhatsAppConversationalLoadStartPolicy>();
        services.AddScoped<IWhatsAppAssistantDispatchService, WhatsAppAssistantDispatchService>();
        services.AddScoped<IWhatsAppAssistantQueryService, WhatsAppAssistantQueryService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, WhatsAppAssistantCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, WhatsAppAssistantAgentCapabilitySource>());
        // AB-338, E4: the load's read and proposal, offered only to a turn with a load in course (I4).
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, WhatsAppConversationalLoadCapabilitySource>());

        // La invitación por WhatsApp y su estado de entrega, al lado del correo del núcleo. TryAddEnumerable: uno por canal
        // aunque este registro se llame dos veces.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IInvitationChannel, WhatsAppInvitationChannel>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IInvitationDeliveryStatusSource, WhatsAppInvitationDeliveryStatusSource>());

        // El contacto del chat, atado al número de la cuenta: PhoneNumberLinker toma sus locks y le avisa cada cambio.
        // TryAddEnumerable: registrado dos veces, tomaría dos veces los locks.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPhoneLinkParticipant, WhatsAppPhoneLinkParticipant>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, WhatsAppPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILiveNoticeTypeSource, WhatsAppLiveNoticeTypeSource>());

        services.AddScoped<IWhatsAppFlowPublicationService, WhatsAppFlowPublicationService>();
        services.AddScoped<IWhatsAppFlowStatusService, WhatsAppFlowStatusService>();
        services.AddScoped<IWhatsAppFlowDispatchService, WhatsAppFlowDispatchService>();
        services.AddScoped<IWhatsAppFlowDeprecationService, WhatsAppFlowDeprecationService>();
        services.AddScoped<WhatsAppCodeQuotaGuard>();
        services.AddScoped<WhatsAppCodeIssuer>();
        services.AddScoped<WhatsAppContactLinker>();
        services.AddScoped<WhatsAppAccessReplyPolicy>();
        services.AddScoped<IWhatsAppLoginCodeService, WhatsAppLoginCodeService>();
        services.AddScoped<IProfileWhatsAppService, ProfileWhatsAppService>();
        services.AddScoped<IProfileWhatsAppChatService, ProfileWhatsAppChatService>();
        services.AddScoped<IWhatsAppDeliveryService, WhatsAppDeliveryService>();
        services.AddScoped<IWhatsAppWebhookPersistence, WhatsAppWebhookPersistence>();
        services.AddScoped<IWhatsAppWebhookService, WhatsAppWebhookService>();
        services.AddScoped<IWhatsAppInboundService, WhatsAppInboundService>();
        // ADR 0039: la vuelta de cada contacto, que corre el handler de su aviso; sus pasos los corre Infrastructure.
        services.AddScoped<IWhatsAppInboundRoundService, WhatsAppInboundRoundService>();
        services.AddScoped<IWhatsAppOutgoingRoundService, WhatsAppOutgoingRoundService>();
        services.AddScoped<IWhatsAppAccessRoundService, WhatsAppAccessRoundService>();
        services.AddScoped<IWhatsAppFlowRoundService, WhatsAppFlowRoundService>();
        services.AddScoped<IWhatsAppFlowReplyRoundService, WhatsAppFlowReplyRoundService>();
        services.AddScoped<IWhatsAppFlowDeprecationRoundService, WhatsAppFlowDeprecationRoundService>();
        services.AddScoped<WhatsAppAudioAccessPolicy>();
        services.AddScoped<WhatsAppAudioStoragePolicy>();
        services.AddScoped<WhatsAppAudioPreparationPolicy>();
        services.AddScoped<WhatsAppAudioPresentationPolicy>();
        services.AddScoped<IWhatsAppAudioService, WhatsAppAudioService>();
        services.AddScoped<IWhatsAppAudioContentService, WhatsAppAudioContentService>();
        services.AddScoped<IWhatsAppAudioDispatchService, WhatsAppAudioDispatchService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, WhatsAppAudioRetentionSource>());
        services.AddScoped<WhatsAppSpreadsheetPreparationPolicy>();
        services.AddScoped<WhatsAppSpreadsheetReplyPolicy>();
        services.AddScoped<IWhatsAppSpreadsheetDispatchService, WhatsAppSpreadsheetDispatchService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, WhatsAppSpreadsheetRetentionSource>());
        services.AddScoped<WhatsAppReceivedDocumentPreparationPolicy>();
        services.AddScoped<WhatsAppReceivedDocumentReplyPolicy>();
        services.AddScoped<WhatsAppReceivedDocumentReadingPolicy>();
        services.AddScoped<IWhatsAppReceivedDocumentDispatchService, WhatsAppReceivedDocumentDispatchService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, WhatsAppReceivedDocumentRetentionSource>());
        services.AddScoped<IWhatsAppChatService, WhatsAppChatService>();
        services.AddScoped<IWhatsAppChatResumeService, WhatsAppChatResumeService>();
        services.AddScoped<WhatsAppChatResumePolicy>();
        services.AddScoped<IWhatsAppChatModeService, WhatsAppChatModeService>();
        services.AddScoped<IWhatsAppChatQueryService, WhatsAppChatQueryService>();
        services.AddScoped<WhatsAppChatRecordsPolicy>();
        services.AddScoped<IWhatsAppChatLoadService, WhatsAppChatLoadService>();
        services.AddScoped<IWhatsAppFormService, WhatsAppFormService>();
        services.AddScoped<WhatsAppFormBindingPolicy>();
        services.AddScoped<WhatsAppFormSendPolicy>();
        services.AddScoped<WhatsAppFlowSessionIssuer>();
        services.AddScoped<WhatsAppFlowRejectionPolicy>();
        services.AddScoped<WhatsAppFlowSessionVerifier>();
        services.AddScoped<WhatsAppFormDispatchPolicy>();
        services.AddScoped<IWhatsAppAssistantContentRetentionService, WhatsAppAssistantContentRetentionService>();
        services.AddScoped<IWhatsAppFormSendService, WhatsAppFormSendService>();
        services.AddScoped<WhatsAppFlowMediaRecorder>();
        services.AddScoped<IWhatsAppFlowReplyService, WhatsAppFlowReplyService>();
        services.AddScoped<IWhatsAppFlowReplyStateService, WhatsAppFlowReplyStateService>();
        services.AddScoped<IWhatsAppFormMessageDispatchService, WhatsAppFormMessageDispatchService>();
        services.AddScoped<IWhatsAppChatDispatchService, WhatsAppChatDispatchService>();

        // Solo los validadores del módulo: los del núcleo los registra AddApplication, que deja afuera estos.
        services.AddValidatorsFromAssembly(
            typeof(WhatsAppApplicationRegistration).Assembly,
            filter: result => IsOfTheModule(result.ValidatorType),
            includeInternalTypes: true);

        return services;
    }

    private static bool IsOfTheModule(Type type)
    {
        var moduleNamespace = typeof(WhatsAppApplicationRegistration).Namespace!;

        return type.Namespace is { } name
            && (name == moduleNamespace || name.StartsWith(moduleNamespace + ".", StringComparison.Ordinal));
    }
}
