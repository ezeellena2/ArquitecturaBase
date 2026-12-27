using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

internal sealed class PreparedAssistantCapabilitySource(IReadOnlyList<AssistantCapabilityDefinition> definitions) : IAssistantCapabilitySource, IAssistantCapabilityExecutor
{
    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } = definitions;
    public IReadOnlyList<AssistantExternalToolOffer> ExternalTools { get; set; } = [];
    /// <summary>What the owner answers when it rejects a proposal: its reasons, for the model to correct it. Without it, nothing may execute.</summary>
    public AssistantCapabilityPayload? Rejection { get; init; }
    public int Calls { get; private set; }
    public int ListCalls { get; private set; }
    public Task<IReadOnlyList<AssistantExternalToolOffer>> ListExternalToolsAsync(AssistantCapabilityReference capability,
        AssistantChannelContext context, CancellationToken cancellationToken)
    {
        ListCalls++;
        return Task.FromResult(ExternalTools);
    }

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        Calls++;
        if (Rejection is not null) return Task.FromResult<Result<AssistantCapabilityResponse>>(new AssistantCapabilityResponse("rejected", Rejection, [], 1));
        throw new InvalidOperationException("Building the catalog must not execute a capability.");
    }
    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        Rejection ?? throw new InvalidOperationException("Building the catalog must not parse content.");

    public static AssistantCapabilityDefinition Definition(string id = "users.summary", int version = 1,
        AssistantCapabilityKind kind = AssistantCapabilityKind.Read, params string[] permissions) =>
        new(id, version, kind, "Fictional bounded capability",
            "{\"type\":\"object\",\"properties\":{},\"required\":[],\"additionalProperties\":false}",
            "{\"type\":\"object\",\"properties\":{},\"required\":[],\"additionalProperties\":false}",
            new(permissions, []), new(4096, 16384, 50, 5));
}

internal sealed record FictionalAssistantProposalPayload(Guid DefinitionId, string PrivateText) : AssistantCapabilityPayload;
