using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Validation;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Interfaces.Channels;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence;
public static class ArtificialIntelligenceApplicationRegistration
{
    public static IServiceCollection AddArtificialIntelligenceApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(new AiAssistantLimits());
        services.TryAddScoped<IAiConnectionService, AiConnectionService>();
        services.TryAddScoped<IAiAssistantService, AiAssistantService>();
        services.TryAddScoped<IAiAssistantAudioService, AiAssistantAudioService>();
        services.TryAddScoped<AiAssistantHomeAudioPolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, AiAssistantAudioRetentionSource>());
        services.TryAddScoped<IAiAssistantFileTurnService, AiAssistantFileTurnService>();
        services.TryAddScoped<AiAssistantHomeAttachmentPolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, AiAssistantAttachmentRetentionSource>());
        services.TryAddScoped<IAiAssistantDocumentService, AiAssistantDocumentService>();
        services.TryAddScoped<AiAssistantHomeDocumentPolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPrivateFileRetentionSource, AiAssistantDocumentRetentionSource>());
        services.Replace(ServiceDescriptor.Scoped<IAssistantOperations, AiAssistantOperations>());
        services.Replace(ServiceDescriptor.Scoped<IAssistantProposalLookup, AiAssistantProposalLookup>());
        services.Replace(ServiceDescriptor.Scoped<IBusinessKnowledgeSource, AiBusinessKnowledgeSource>());
        services.TryAddScoped<IAiAssistantDispatchService, AiAssistantDispatchService>();
        // ADR 0039: la vuelta de la cola del asistente, que corre el handler de su aviso; el turno lo corre Infrastructure.
        services.TryAddScoped<IAiAssistantTurnService, AiAssistantTurnService>();
        services.TryAddScoped<IAiAssistantExecutionService, AiAssistantExecutionService>();
        services.TryAddScoped<IAiAssistantRetentionService, AiAssistantRetentionService>();
        services.TryAddScoped<AiAssistantRetentionPolicy>();
        services.TryAddScoped<AiAssistantCapabilityCatalogPolicy>();
        services.TryAddScoped<AiAssistantAccessGuard>();
        services.TryAddScoped<AiAssistantTextProfilePolicy>();
        services.TryAddScoped<AiAssistantTechnicalProfilePolicy>();
        services.TryAddScoped<AiAssistantResponsePolicy>();
        services.TryAddScoped<AiAssistantBootstrapPolicy>();
        services.TryAddScoped<AiAssistantReadPolicy>();
        services.TryAddScoped<AiAssistantAdmissionPolicy>();
        services.TryAddScoped<AiAssistantSubmissionPolicy>();
        services.TryAddScoped<AiAssistantDispatchGuard>();
        services.TryAddScoped<AiAssistantContextPolicy>();
        services.TryAddScoped<AiAssistantObservationPolicy>();
        services.TryAddScoped<AiAssistantStepScopePolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, AiBusinessSystemQuerySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.SubmitAiAssistantTurnRequest>, SubmitAiAssistantTurnRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.CancelAiAssistantTurnRequest>, CancelAiAssistantTurnRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.ListAiConversationsRequest>, ListAiConversationsRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.ListAiAssistantTurnsRequest>, ListAiAssistantTurnsRequestValidator>());
        services.TryAddScoped<IAiBusinessInformationService, AiBusinessInformationService>();
        services.TryAddScoped<AiBusinessInformationChangeRecorder>();
        services.TryAddScoped<IAiKeyRingControlService, AiKeyRingControlService>();
        services.TryAddScoped<IBusinessPlacesService, BusinessPlacesService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.SearchBusinessPlacesRequest>, SearchBusinessPlacesRequestValidator>());
        services.TryAddScoped<IAiUsageService, AiUsageService>();
        services.TryAddScoped<IAiWorkloadService, AiWorkloadService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.AiUsageRequest>, AiUsageRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.UpdateAiModelPriceRequest>, UpdateAiModelPriceRequestValidator>());
        services.TryAddScoped<IAiModelCatalogService, AiModelCatalogService>();
        services.TryAddScoped<IAiConnectionCheckService, AiConnectionCheckService>();
        services.TryAddScoped<IAiConnectionCheckSteps, AiConnectionCheckSteps>();
        services.TryAddScoped<AiConnectionProbePolicy>();
        services.TryAddScoped<AiConnectionLastCheckPolicy>();
        services.TryAddScoped<AiConnectionCandidatePolicy>();
        services.TryAddScoped<AiConnectionChangeRecorder>();
        services.TryAddScoped<AiConnectionUpdatePolicy>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, AiPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, AiAssistantClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.UpdateAiConnectionRequest>, UpdateAiConnectionRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.CheckAiConnectionRequest>, CheckAiConnectionRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.UpdateAiBusinessInformationRequest>, UpdateAiBusinessInformationRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<Models.ListAiModelsRequest>, ListAiModelsRequestValidator>());
        return services;
    }
}
