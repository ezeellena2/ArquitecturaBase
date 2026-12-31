using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

// A neutral owner requiring a permission the scenario's linked account already has.
internal sealed class WhatsAppPersonalReadProbe : IAssistantPersonalReadSource
{
    private const string Schema = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
    public int SourceLookups { get; private set; }
    public int Executions { get; private set; }
    public AssistantReadProposal Receipt { get; } = new(Guid.NewGuid(), 7, []);

    public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
    [
        new(AssistantReadProposal.Reference.Id, AssistantReadProposal.Reference.Version, AssistantCapabilityKind.Proposal, "Count", Schema, Schema,
            new(["formrecords.create"], ["formrecords.create"]), new(512, 1024, 1, 5))
            { Conversation = [new(AssistantConversationTurn.Person, 200)] }
    ];

    public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken)
    {
        SourceLookups++;
        return Task.FromResult<IReadOnlyList<string>>(["test"]);
    }

    public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) =>
        Task.FromResult(context.AllowedCapabilities.Contains(AssistantReadProposal.Reference)
            && proposal.ConnectionId == Receipt.ConnectionId && proposal.Revision == Receipt.Revision);

    public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken)
    {
        Executions++;
        throw new InvalidOperationException("Recovering a turn must not repeat a personal read.");
    }

    public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
        throw new NotSupportedException();
}
