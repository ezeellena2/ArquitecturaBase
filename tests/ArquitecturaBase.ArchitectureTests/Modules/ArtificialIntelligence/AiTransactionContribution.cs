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
    // ADR 0046: the voluntary check reserves (AiConnectionCheckSteps), calls the provider outside any transaction and records what it saw.
    public IReadOnlyCollection<string> StepCoordinators =>
        ["ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiConnectionCheckService"];
    public IReadOnlyCollection<string> AdditionalUseCaseEntryPoints =>
        ["ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels.AiAssistantOperations"];

    public IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers.AiAssistantCoordinator"] =
                "Espera corta acotada durante un turno activo (renovación de lease o cancelación) y drenaje de apagado, nunca en reposo.",
        };
}
