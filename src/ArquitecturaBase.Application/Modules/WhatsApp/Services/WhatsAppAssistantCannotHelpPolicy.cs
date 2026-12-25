using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): the fixed texts of whatsapp.reply@2 for a message without a case, «I cannot answer that» and the greeting. Both name
/// only what this person can use now: the forms the assistant can offer them, the data questions, the business information, the support
/// request when this turn offers it and talking to a person. The conversation, Probar and the operator's suggestion build them here; it only reads.
/// </summary>
internal sealed class WhatsAppAssistantCannotHelpPolicy(IWhatsAppAssistantAgentReader agents, IStructuredFormSource forms,
    IBusinessKnowledgeSource knowledge, IPermissionService permissions, WhatsAppAssistantCapabilityPolicy capabilities)
{
    private static readonly Dictionary<string, string> None = [];

    /// <summary>The owner of the data questions, which a reply also asks before it delivers their answer.</summary>
    public IAssistantPersonalReadSource? PersonalReads => capabilities.PersonalReads;

    /// <summary>Whether a proposal asks for one of the fixed texts, which only the second version of the reply has.</summary>
    public static bool Handles(AssistantObservedProposal proposal) =>
        proposal.Capability is { Id: WhatsAppAssistantAgentCapabilitySource.ReplyId, Version: 2 }
        && proposal.Payload is WhatsAppAssistantReplyPayload { Kind: WhatsAppAssistantReplyPayload.CannotHelp or WhatsAppAssistantReplyPayload.Greeting,
            CaseSource: "fallback", CaseId: null };

    /// <summary>The texts for the person by the kind that asks for them; empty when no proposal does (then nothing is read) or no agent is saved.</summary>
    public async Task<IReadOnlyDictionary<string, string>> ListTextsAsync(IReadOnlyList<AssistantObservedProposal> proposals,
        AssistantChannelContext context, CancellationToken ct)
    {
        if (!proposals.Any(Handles) || context.SubjectUserId is not { } subjectUserId || await agents.FindMainAsync(ct) is not { } agent) return None;
        var culture = context.Culture;
        // A data answer and one with the business information both go out as a drafted reply: turned off in Límites, neither is offered.
        var drafts = agent.Limits.AllowedActions.Contains(WhatsAppAssistantActionKind.DraftedReply);
        var others = new List<string>();
        if (drafts && await AnswersDataAsync(subjectUserId, ct)) others.Add("AssistantHelpsData");
        if (drafts && WhatsAppAssistantAgentViewPolicy.Knowledge(await knowledge.ReadAsync(culture, ct)) is { Available: true, Facts.Count: > 0 })
            others.Add("AssistantHelpsBusiness");
        if (await capabilities.OffersSupportAsync(context, agent, ct)) others.Add("AssistantHelpsSupport");
        if (WhatsAppAssistantHandoffPolicy.Allowed(agent)) others.Add("AssistantHelpsPerson");
        var offered = await forms.ListOfferableFormsAsync(subjectUserId, culture, ct);
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [WhatsAppAssistantReplyPayload.CannotHelp] = Compose("AssistantCannotHelp", offered, others, culture),
            [WhatsAppAssistantReplyPayload.Greeting] = Compose("AssistantGreeting", offered, others, culture),
        };
    }

    // As the context of a conversation offers them (WhatsAppAssistantAccessPolicy).
    private async Task<bool> AnswersDataAsync(Guid subjectUserId, CancellationToken ct)
    {
        if (capabilities.ReadPermissions is not { } required || PersonalReads is not { } owner) return false;
        var granted = await permissions.GetPermissionsAsync(subjectUserId, ct);
        return required.Actor.Concat(required.Subject).All(granted.Contains) && (await owner.ListSourceCodesAsync(ct)).Count != 0;
    }

    private static string Compose(string key, IReadOnlyList<StructuredAssistantFormRow> forms, List<string> others, string culture)
    {
        if (forms.Count + others.Count == 0) return AssistantTerminalTexts.Get(key + "Alone", culture);
        var opening = AssistantTerminalTexts.Get(key, culture);
        var closing = others.Select(other => Line(AssistantTerminalTexts.Get(other, culture))).ToArray();
        // One WhatsApp message holds it: with very many forms the last names stay out, never what is not a form.
        var room = WhatsAppMessage.MaxBodyLength - opening.Length - closing.Sum(line => line.Length);
        var names = new List<string>();
        foreach (var line in forms.Select(form => Line(form.Name)))
        {
            if (line.Length > room) break;
            room -= line.Length;
            names.Add(line);
        }

        return string.Concat([opening, .. names, .. closing]);
    }

    private static string Line(string text) => "\n• " + text;
}
