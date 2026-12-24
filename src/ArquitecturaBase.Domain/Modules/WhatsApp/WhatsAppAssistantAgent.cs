using System.Text.Json;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.WhatsApp;

/// <summary>
/// Casos del asistente: the agent that answers the conversations in Asistente mode, with its profile, own cases, limits and
/// allowed actions. A message that matches no case is answered with what the assistant has, or with what it can help with (CO4-B). It is a row, not a single setting, so the Agents stage adds more rows; today there is only
/// the main one. Saved whole, with a revision and 409, like the rest of the internal configuration (ADR 0018). Until it is saved
/// the assistant does what it did before: it offers forms and answers nothing else.
/// </summary>
public sealed partial class WhatsAppAssistantAgent : Entity, IAuditable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private WhatsAppAssistantAgent() { }

    public bool IsMain { get; private set; }
    public string OriginalCulture { get; private set; } = "es";
    public long Revision { get; private set; }
    public WhatsAppAssistantProfile Profile { get; private set; } = new("", "", "", "", "", new(null, null));
    public IReadOnlyList<WhatsAppAssistantCase> Cases { get; private set; } = [];

    public WhatsAppAssistantLimits Limits { get; private set; } = WhatsAppAssistantAgentLimits.DefaultLimits;
    public bool SupportCaseActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>
    /// The action of what the model marks as «No responder» without a case. It is not what a message without a case gets: since
    /// CO4-B (2026-12-23) that one is answered. «Cualquier otra cosa» left the product on 2026-12-21, so nobody configures it.
    /// </summary>
    public static WhatsAppAssistantAction NoCase { get; } = new(WhatsAppAssistantActionKind.NoReply);

    /// <summary>The main agent, before its first save; its texts are written in <paramref name="originalCulture"/>.</summary>
    public static WhatsAppAssistantAgent Create(string originalCulture)
    {
        if (originalCulture is not ("es" or "en")) throw new ArgumentException("The agent's original language is es or en.", nameof(originalCulture));
        return new WhatsAppAssistantAgent { IsMain = true, OriginalCulture = originalCulture };
    }

    /// <summary>
    /// Saves the four tabs at once. Texts are trimmed; a case keeps only what its action uses. Saving the same configuration
    /// writes nothing and keeps the revision (the value is false).
    /// </summary>
    public Result<bool> Update(WhatsAppAssistantProfile profile, IReadOnlyList<WhatsAppAssistantCase> cases,
        WhatsAppAssistantLimits limits, bool supportCaseActive = true)
    {
        var rules = new Rules(OriginalCulture);
        var normalized = rules.Normalize(profile, cases, limits);
        if (!rules.Valid) return WhatsAppAssistantAgentErrors.Invalid;
        if (Revision > 0 && Same(normalized, supportCaseActive))
        {
            return false;
        }

        (Profile, Cases, Limits) = normalized;
        SupportCaseActive = supportCaseActive;
        Revision = checked(Revision + 1);
        return true;
    }

    public override string ToString() => "WhatsAppAssistantAgent { content: [REDACTED] }";

    private bool Same((WhatsAppAssistantProfile Profile, IReadOnlyList<WhatsAppAssistantCase> Cases, WhatsAppAssistantLimits Limits) next,
        bool supportCaseActive) =>
        SupportCaseActive == supportCaseActive
        && Json(Profile) == Json(next.Profile)
        && Json(Cases) == Json(next.Cases)
        && Json(Limits) == Json(next.Limits);

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);
}
