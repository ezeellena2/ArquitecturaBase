using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

public sealed record AiConnectionMetadata(AiProvider Provider, string Model, bool HasCredential, bool Enabled,
    long Revision, int ConversationRetentionDays);
