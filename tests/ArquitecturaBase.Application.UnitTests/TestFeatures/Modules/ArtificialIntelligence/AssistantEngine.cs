using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

/// <summary>
/// The only place where the tests build the real engine and its two entrances. When a piece moves, its construction changes here and
/// the tests stay as they are. <paramref name="contexts"/> is null when the test starts from a prepared context.
/// </summary>
internal sealed class AssistantEngine(AiAssistantContextPolicy? contexts, AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog,
    IAssistantCapabilityExecutor capabilities, ILlmConversationClient client, AiAssistantLimits limits, TimeProvider clock)
{
    public AiAssistantExecutionService Execution { get; } = new(contexts!, new(guard, catalog), catalog,
        new(guard, catalog, capabilities, limits, clock), client, limits, clock,
        NullLogger<AiAssistantExecutionService>.Instance);

    public Task<Result<AiAssistantExecutionContextResponse>> PreloadAsync(AiAssistantExecutionContextResponse context, CancellationToken ct) =>
        Execution.PreloadAsync(context, ct);

    public static AiAssistantContextPolicy Contexts(IAiAssistantReader reader, IAiConnectionReader connections, AiAssistantAccessGuard guard,
        AiAssistantResponsePolicy responses, AiConnectionCandidatePolicy credentials, AiAssistantCapabilityCatalogPolicy catalog,
        AiAssistantLimits limits, TimeProvider clock) => new(reader, connections, guard, responses, credentials, catalog, limits, clock);

    public static AiAssistantSubmissionPolicy Submissions(IAiAssistantRepository repository, AiAssistantAdmissionPolicy admission,
        IAiConnectionReader connections, AiAssistantAccessGuard guard, IAiConversationProtector protector,
        IAiAssistantRequestFingerprint fingerprint, AiAssistantLimits limits, AiAssistantResponsePolicy responses) =>
        new(repository, admission, connections, guard, protector, fingerprint, limits, responses);
}
