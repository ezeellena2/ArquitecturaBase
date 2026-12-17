namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>A personal read requested from a published source. No result, message or recipient comes from the model.</summary>
public sealed record AssistantReadProposal(string Selection, string Tool, string Arguments) : AssistantCapabilityPayload
{
    public static AssistantCapabilityReference Reference { get; } = new("business.propose-read", 1);
}
