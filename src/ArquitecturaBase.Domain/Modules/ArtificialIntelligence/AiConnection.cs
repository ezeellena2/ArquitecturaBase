using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

public sealed class AiConnection : Entity, IAuditable
{
    /// <summary>RC1-A: how many days the Home assistant keeps a conversation, with its audios and documents, until shortened.</summary>
    public const int InitialConversationRetentionDays = 30;

    private AiConnection() { }
    public int Scope { get; private set; } = 1;
    public AiProvider Provider { get; private set; }
    public string Model { get; private set; } = string.Empty;
    /// <summary>ADR 0046: the region (Model Studio) or the HTTPS URL (compatible service) the key belongs to; null for the others.</summary>
    public string? Endpoint { get; private set; }
    public string? ProtectedApiKey { get; private set; }
    public bool Enabled { get; private set; }
    public long Revision { get; private set; }
    /// <summary>A quota-only edit advances Revision but keeps the revision sealed by running turns and open Home sessions.</summary>
    public long? AssistantRevision { get; private set; }
    public int? HomeDailyQuota { get; private set; }
    public int ConversationRetentionDays { get; private set; } = InitialConversationRetentionDays;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }
    public static AiConnection Create() => new();

    /// <summary>
    /// The retention goes from one day to <paramref name="conversationRetentionCeilingDays"/>, the installation's ceiling
    /// (ArtificialIntelligence:Assistant:Limits:RetentionDays), which only Application knows.
    /// </summary>
    public Result Update(AiProvider provider, string model, string? protectedApiKey, bool enabled,
        int conversationRetentionDays = InitialConversationRetentionDays, int conversationRetentionCeilingDays = InitialConversationRetentionDays,
        string? endpoint = null, int? homeDailyQuota = null, int installationDailyQuota = 0)
    {
        if (!Enum.IsDefined(provider) || model is null) return AiConnectionErrors.Invalid;
        var identifier = AiModelIdentifier.Normalize(provider, model);
        if (!AiModelIdentifier.IsValid(identifier)) return AiConnectionErrors.Invalid;
        var destination = AiProviderEndpoint.Normalize(provider, endpoint);
        if (destination.IsFailure) return destination.Error;
        if (conversationRetentionDays < 1 || conversationRetentionDays > conversationRetentionCeilingDays)
            return AiConnectionErrors.RetentionInvalid;
        if (homeDailyQuota is < 1 || homeDailyQuota > installationDailyQuota) return AiConnectionErrors.HomeDailyQuotaInvalid;
        if (enabled && string.IsNullOrEmpty(protectedApiKey)) return AiConnectionErrors.CredentialRequired;
        var quotaOnly = HomeDailyQuota != homeDailyQuota && Provider == provider && Model == identifier
            && Endpoint == destination.Value && ProtectedApiKey == protectedApiKey && Enabled == enabled
            && ConversationRetentionDays == conversationRetentionDays;
        AssistantRevision = quotaOnly ? AssistantRevision ?? Revision : null;
        HomeDailyQuota = homeDailyQuota;
        Provider = provider;
        Model = identifier;
        Endpoint = destination.Value;
        ProtectedApiKey = protectedApiKey;
        Enabled = enabled;
        ConversationRetentionDays = conversationRetentionDays;
        Revision = checked(Revision + 1);
        return Result.Success();
    }

    public override string ToString() => "AiConnection { credential: [REDACTED] }";
}
