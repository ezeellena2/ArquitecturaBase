using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
/// <summary>The saved connection; ConversationRetentionDays is the days the administrator chose to keep Home conversations (RC1-A).</summary>
public sealed record AiConnectionRow(AiProvider Provider, string Model, string? ProtectedApiKey, bool Enabled, long Revision,
    int ConversationRetentionDays = AiConnection.InitialConversationRetentionDays)
{
    /// <summary>ADR 0046: the region or URL the saved key belongs to; null for a provider with a fixed destination.</summary>
    public string? Endpoint { get; init; }

    public int? HomeDailyQuota { get; init; }
    public long? AssistantRevision { get; init; }
    public long TurnRevision => AssistantRevision ?? Revision;

    /// <summary>Whom the saved key belongs to.</summary>
    public AiCredentialScope Scope => new(Provider, Endpoint);

    /// <summary>The days Home conversations are kept: the saved ones, never beyond the installation's ceiling.</summary>
    public int HomeRetentionDays(int ceilingDays) => Math.Clamp(ConversationRetentionDays, 1, ceilingDays);

    public AiConnectionResponse ToResponse(AiAssistantLimits limits) => AiConnectionResponse.Of(Provider, Model, ProtectedApiKey is not null, Enabled,
        Revision, ConversationRetentionDays, limits, Endpoint, HomeDailyQuota);
    public override string ToString() => "AiConnectionRow { credential: [REDACTED] }";
}
