namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>A server-owned receipt for a personal read. Query results stay separate from connection identifiers.</summary>
/// <remarks>Before source selection both identifiers are null and Metadata holds only the offered source codes.</remarks>
public sealed record AssistantReadProposal(Guid? ConnectionId, long? Revision, IReadOnlyList<string> Metadata) : AssistantCapabilityPayload
{
    public static AssistantCapabilityReference Reference { get; } = new("business_query", 1);
}
