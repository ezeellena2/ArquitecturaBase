using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

internal sealed class NeutralSupportCapabilitySource(AssistantCapabilityReference capability) : IAssistantCapabilitySource
{
    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(capability.Id, capability.Version, AssistantCapabilityKind.Proposal, "Neutral support proposal",
            """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
            """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
            new([], []), new(1024, 1024, 1, 5))
        {
            Role = AssistantCapabilityRole.SupportRequest,
            Conversation = [new(Turn.Person, 190), new(Turn.DocumentWithRequest, 190), new(Turn.PhotoAlone, 30), new(Turn.Test, 60)],
        },
    ];
    public Task<ArquitecturaBase.Domain.Results.Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public ArquitecturaBase.Domain.Results.Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference reference, string outputJson) =>
        throw new NotSupportedException();
}
