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
/// the tests stay as they are. <c>contexts</c> is null when the test starts from a prepared context.
/// </summary>
internal sealed class AssistantEngine
{
    private readonly AiAssistantPreloadPolicy preloads;

    public AssistantEngine(AiAssistantContextPolicy? contexts, AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog,
        IAssistantCapabilityExecutor capabilities, ILlmConversationClient client, AiAssistantLimits limits, TimeProvider clock)
    {
        var scopes = new AiAssistantStepScopePolicy(guard, catalog);
        var observations = new AiAssistantObservationPolicy(guard, catalog, capabilities, limits, clock);
        preloads = new(catalog, scopes, observations, limits);
        Execution = new(contexts!, preloads, client, new(catalog, scopes, observations, limits), scopes, limits, clock,
            NullLogger<AiAssistantExecutionService>.Instance);
    }

    public AiAssistantExecutionService Execution { get; }

    public Task<Result<AiAssistantExecutionContextResponse>> PreloadAsync(AiAssistantExecutionContextResponse context, CancellationToken ct) =>
        preloads.PreloadAsync(context, ct);

    public static AiAssistantContextPolicy Contexts(IAiAssistantReader reader, IAiConnectionReader connections, AiAssistantAccessGuard guard,
        AiAssistantResponsePolicy responses, AiConnectionCandidatePolicy credentials, AiAssistantCapabilityCatalogPolicy catalog,
        AiAssistantLimits limits, TimeProvider clock) =>
        new(new(reader, connections, guard, responses, credentials, catalog, clock), new(guard, limits, clock),
            new(reader, guard, responses, catalog, limits, clock), new(catalog), reader, responses, limits);

    public static AiAssistantSubmissionPolicy Submissions(IAiAssistantRepository repository, AiAssistantAdmissionPolicy admission,
        IAiConnectionReader connections, AiAssistantAccessGuard guard, IAiConversationProtector protector,
        IAiAssistantRequestFingerprint fingerprint, AiAssistantLimits limits, AiAssistantResponsePolicy responses) =>
        new(repository, admission, connections, guard, limits, responses, new(repository, guard, responses, protector, limits),
            new(repository, fingerprint, guard, protector));
}
