using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class FakePersonalReadSource : IAssistantPersonalReadSource
{
    /// <summary>The verified databases; empty when there is none.</summary>
    public IReadOnlyList<string> SourceCodes { get; init; } = ["test"];
    public int SourceLookups { get; private set; }
    public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken)
    {
        SourceLookups++;
        return Task.FromResult(SourceCodes);
    }
    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; init; } =
    [
        new(AssistantReadProposal.Reference.Id, 1, AssistantCapabilityKind.Proposal, "Count", "{}", "{}",
            new(["reports.read"], ["reports.read"]), new(512, 1024, 1, 5)) { Conversation = [new(AssistantConversationTurn.Person, 200)] }
    ];

    public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) =>
        Task.FromResult(proposal.Revision == 7 && context.AllowedCapabilities.Contains(AssistantReadProposal.Reference));

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        throw new NotSupportedException();
}
