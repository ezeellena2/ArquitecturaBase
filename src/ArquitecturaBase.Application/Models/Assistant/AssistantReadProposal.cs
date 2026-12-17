namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>A server-owned receipt for a personal read. Business rows never travel in a provider continuation.</summary>
public sealed record AssistantReadProposal(Guid ConnectionId, long Revision, IReadOnlyList<string> Metadata) : AssistantCapabilityPayload
{
    // Local composition exists only while executing the tool. Persist the answer separately from the receipt.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LocalAnswer { get; init; }

    public static AssistantCapabilityReference Reference { get; } = new("business_query", 1);
}
