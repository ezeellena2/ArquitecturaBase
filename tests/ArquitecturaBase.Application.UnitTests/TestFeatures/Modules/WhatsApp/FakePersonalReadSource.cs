using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class FakePersonalReadSource : IAssistantPersonalReadSource
{
    public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["test"]);
    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(AssistantReadProposal.Reference.Id, 1, AssistantCapabilityKind.Proposal, "Count", "{}", "{}",
            new(["reports.read"], ["reports.read"]), new(512, 1024, 1, 5))
    ];

    public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) =>
        Task.FromResult(proposal.Revision == 7 && context.AllowedCapabilities.Contains(AssistantReadProposal.Reference));

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        throw new NotSupportedException();
}
