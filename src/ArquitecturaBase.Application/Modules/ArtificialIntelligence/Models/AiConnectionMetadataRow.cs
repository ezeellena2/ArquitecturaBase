using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

public sealed record AiConnectionMetadataRow(AiProvider Provider, string Model, bool HasCredential, bool Enabled,
    long Revision, int ConversationRetentionDays)
{
    public int? HomeDailyQuota { get; init; }
    public string? Endpoint { get; init; }
}
