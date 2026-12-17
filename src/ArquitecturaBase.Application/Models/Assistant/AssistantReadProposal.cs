namespace ArquitecturaBase.Application.Models.Assistant;

/// <summary>Identifies the private publication and read to reauthorize before delivering the grounded answer.</summary>
public sealed record AssistantReadProposal(string Selection, string Tool, string Arguments) : AssistantCapabilityPayload
{
    public static AssistantCapabilityReference Reference { get; } = new("business.propose-read", 1);
}
