using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
/// <summary>
/// The connection the screen shows. RC1-A: ConversationRetentionDays is how many days Home conversations are kept, at most
/// ConversationRetentionCeilingDays, the installation's ceiling (ArtificialIntelligence:Assistant:Limits:RetentionDays).
/// </summary>
public sealed record AiConnectionResponse(AiProvider Provider, string Model, bool HasCredential, bool Enabled, long Revision,
    int ConversationRetentionDays, int ConversationRetentionCeilingDays)
{
    public int HomeDailyQuota { get; init; }
    public int DefaultHomeDailyQuota { get; init; }
    public int InstallationDailyQuota { get; init; }
    public bool UsesDefaultHomeDailyQuota { get; init; }

    private static IReadOnlyCollection<AiProvider> SupportedProviders { get; } = Enum.GetValues<AiProvider>();
    public IReadOnlyCollection<AiProvider> Providers { get; } = SupportedProviders;

    /// <summary>ADR 0046: the region (Model Studio) or the HTTPS URL (compatible service) of the saved connection; null for the others.</summary>
    public string? Endpoint { get; init; }

    /// <summary>ADR 0046: the last voluntary check of this revision, if any; never a permission.</summary>
    public AiConnectionCheckResponse? LastCheck { get; init; }

    /// <summary>The regions Model Studio admits, in the order the screen offers them.</summary>
    public IReadOnlyList<string> ModelStudioRegions { get; } = AiProviderEndpoint.ModelStudioRegions;

    /// <summary>I4: the saved provider is one this version does not know; the connection reads empty and paused, with its revision.</summary>
    public bool UnsupportedProvider { get; init; }

    /// <summary>
    /// What a saved connection shows: one with a provider this version does not know shows none of its values. The retention shows
    /// what applies, the saved days never beyond the ceiling, so the screen starts from a valid value if the ceiling was lowered.
    /// </summary>
    public static AiConnectionResponse Of(AiProvider provider, string model, bool hasCredential, bool enabled, long revision,
        int conversationRetentionDays, AiAssistantLimits limits, string? endpoint, int? homeDailyQuota)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var retentionCeilingDays = limits.RetentionDays;
        var days = Math.Clamp(conversationRetentionDays, 1, retentionCeilingDays);
        AiConnectionResponse response = AiProviders.IsSupported(provider) ? new(provider, model, hasCredential, enabled, revision, days, retentionCeilingDays) { Endpoint = endpoint }
            : new(AiProvider.OpenAI, "", false, false, revision, days, retentionCeilingDays) { UnsupportedProvider = true };
        return response with
        {
            HomeDailyQuota = limits.EffectiveHomeDailyQuota(homeDailyQuota),
            DefaultHomeDailyQuota = limits.ActorDailyQuota,
            InstallationDailyQuota = limits.InstallationDailyQuota,
            UsesDefaultHomeDailyQuota = homeDailyQuota is null,
        };
    }
}
