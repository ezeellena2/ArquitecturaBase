using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;
namespace ArquitecturaBase.ArchitectureTests.Modules.ArtificialIntelligence;
internal sealed class AiTransactionContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<Type> CapabilityReadPorts =>
        [typeof(IAiBusinessInformationReader)];
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.AiAdvisoryLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["ai-connection:", "ai-business-information:", "ai-key-ring:", "ai-assistant-budget:", "ai-assistant-actor:", "ai-assistant-conversation:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    // R8 (ResourceLockKeyTests): una sola fila o un total de toda la instalación.
    private const string AiServices = "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.";
    private const string AiChannels = "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels.";

    public IReadOnlyDictionary<string, string> GlobalLocks { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ai-connection:installation"] = "La conexión es una por instalación: su guardado, su prueba y cada pedido que la usa leen la misma revisión.",
        ["ai-business-information:installation"] = "La información del negocio es una por instalación.",
        ["ai-key-ring:installation"] = "El llavero de claves es uno por instalación.",
        ["ai-assistant-budget:installation"] = "El presupuesto diario es uno para toda la instalación: cada reserva y cada liberación cuentan contra el mismo total.",
        ["ai-model-prices:installation"] = "La tabla de precios de los modelos es una por instalación.",
    };

    public IReadOnlyCollection<string> GlobalLockUseCases { get; } =
    [
        .. GlobalLockUse.Of("ai-assistant-budget:installation", AiChannels, "AiAssistantOperations.CancelAsync", "AiAssistantOperations.SubmitAsync"),
        .. GlobalLockUse.Of("ai-assistant-budget:installation", AiServices,
            "AiAssistantAudioService.SubmitAsync", "AiAssistantDispatchService.BeginProviderStepAsync", "AiAssistantDispatchService.ClaimAsync",
            "AiAssistantDispatchService.CompleteAsync", "AiAssistantDispatchService.ExpireAsync", "AiAssistantDispatchService.FailAsync",
            "AiAssistantDispatchService.RecordProgressAsync", "AiAssistantDispatchService.ReleaseAsync", "AiAssistantDocumentService.SubmitAsync",
            "AiAssistantFileTurnService.SubmitAsync", "AiAssistantRetentionService.PurgeBatchAsync",
            "AiAssistantRetentionService.ReconcileExpiredBatchAsync", "AiAssistantService.CancelAsync", "AiAssistantService.RemoveConversationAsync",
            "AiAssistantService.SubmitAsync"),
        .. GlobalLockUse.Of("ai-connection:installation", AiChannels, "AiAssistantOperations.SubmitAsync"),
        .. GlobalLockUse.Of("ai-connection:installation", AiServices,
            "AiAssistantAudioService.SubmitAsync", "AiAssistantDispatchService.BeginProviderStepAsync", "AiAssistantDispatchService.ClaimAsync",
            "AiAssistantDispatchService.CompleteAsync", "AiAssistantDispatchService.FailAsync", "AiAssistantDispatchService.RecordProgressAsync",
            "AiAssistantDispatchService.ReleaseAsync", "AiAssistantDocumentService.SubmitAsync", "AiAssistantFileTurnService.SubmitAsync",
            "AiAssistantService.SubmitAsync", "AiConnectionCheckService.CheckAsync", "AiConnectionCheckSteps.ReserveAsync",
            "AiConnectionService.UpdateAsync"),
        .. GlobalLockUse.Of("ai-business-information:installation", AiServices, "AiBusinessInformationService.UpdateAsync"),
        .. GlobalLockUse.Of("ai-key-ring:installation", AiServices, "AiKeyRingControlService.CheckAsync"),
        .. GlobalLockUse.Of("ai-model-prices:installation", AiServices, "AiUsageService.UpdatePriceAsync"),
    ];
    // ADR 0046: the voluntary check reserves (AiConnectionCheckSteps), calls the provider outside any transaction and records what it saw.
    public IReadOnlyCollection<string> StepCoordinators =>
        ["ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiConnectionCheckService"];
    public IReadOnlyCollection<string> AdditionalUseCaseEntryPoints =>
        ["ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels.AiAssistantOperations"];

    public IReadOnlyDictionary<string, string> WritesWithoutRevision { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["AiUsageController.UpdatePrice"] = "Lleva la revisión en Revision, null la primera vez que se carga el precio, y responde 409.",
    };

    public IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers.AiAssistantCoordinator"] =
                "Espera corta acotada durante un turno activo (renovación de lease o cancelación) y drenaje de apagado, nunca en reposo.",
        };
}
