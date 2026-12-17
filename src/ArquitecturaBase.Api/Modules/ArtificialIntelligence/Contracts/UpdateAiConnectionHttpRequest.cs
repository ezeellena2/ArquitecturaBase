using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts;
/// <summary>
/// The connection to save. RC1-A: ConversationRetentionDays, from 1 to the ceiling, is the days to keep Home conversations; without it,
/// the saved ones stay.
/// </summary>
public sealed record UpdateAiConnectionHttpRequest(AiProvider Provider, string Model, AiCredentialChange CredentialChange,
    string? ApiKey, bool Enabled, long ExpectedRevision, Guid RequestId, int? ConversationRetentionDays = null)
{
    /// <summary>ADR 0046: the region (AlibabaModelStudio) or HTTPS URL (OpenAICompatible); omitted for the others.</summary>
    public string? Endpoint { get; init; }

    /// <summary>Daily Home questions per user. Omit to keep the saved setting, send null to restore the environment default.</summary>
    public int? HomeDailyQuota
    {
        get;
        init { field = value; ResetHomeDailyQuota = value is null; }
    }
    internal bool ResetHomeDailyQuota { get; private init; }

    public override string ToString() => "UpdateAiConnectionHttpRequest { credential: [REDACTED] }";
}
