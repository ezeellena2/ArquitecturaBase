using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): the fixed «I cannot answer that» of a message that matches no case, for when the model cannot draft it. It names
/// only what this person can use now: the forms the assistant can offer them, the data questions, the business information and
/// talking to a person. The conversation, Probar and the operator's suggestion build it here; it only reads.
/// </summary>
internal sealed class WhatsAppAssistantCannotHelpPolicy(IWhatsAppAssistantAgentReader agents, IStructuredFormSource forms,
    IBusinessKnowledgeSource knowledge, IPermissionService permissions, WhatsAppAssistantCapabilityPolicy capabilities)
{
    /// <summary>The owner of the data questions, which a reply also asks before it delivers their answer.</summary>
    public IAssistantPersonalReadSource? PersonalReads => capabilities.PersonalReads;

    /// <summary>The text for the person, or null when no proposal asks for it (then nothing is read) or no agent is saved.</summary>
    public async Task<string?> FindTextAsync(IReadOnlyList<AssistantObservedProposal> proposals, Guid subjectUserId, string culture, CancellationToken ct)
    {
        if (!proposals.Any(proposal => proposal.Payload is WhatsAppAssistantReplyPayload { Kind: WhatsAppAssistantReplyPayload.CannotHelp })
            || await agents.FindMainAsync(ct) is not { } agent) return null;
        // A data answer and one with the business information both go out as a drafted reply: turned off in Límites, neither is offered.
        var drafts = agent.Limits.AllowedActions.Contains(WhatsAppAssistantActionKind.DraftedReply);
        var others = new List<string>();
        if (drafts && await AnswersDataAsync(subjectUserId, ct)) others.Add("AssistantHelpsData");
        if (drafts && WhatsAppAssistantAgentViewPolicy.Knowledge(await knowledge.ReadAsync(culture, ct)) is { Available: true, Facts.Count: > 0 })
            others.Add("AssistantHelpsBusiness");
        if (WhatsAppAssistantHandoffPolicy.Allowed(agent)) others.Add("AssistantHelpsPerson");
        return Compose(await forms.ListOfferableFormsAsync(subjectUserId, culture, ct), others, culture);
    }

    // As the context of a conversation offers them (WhatsAppAssistantAccessPolicy).
    private async Task<bool> AnswersDataAsync(Guid subjectUserId, CancellationToken ct)
    {
        if (capabilities.ReadPermissions is not { } required || PersonalReads is not { } owner) return false;
        var granted = await permissions.GetPermissionsAsync(subjectUserId, ct);
        return required.Actor.Concat(required.Subject).All(granted.Contains) && (await owner.ListSourceCodesAsync(ct)).Count != 0;
    }

    private static string Compose(IReadOnlyList<StructuredAssistantFormRow> forms, List<string> others, string culture)
    {
        if (forms.Count + others.Count == 0) return AssistantTerminalTexts.Get("AssistantCannotHelpAlone", culture);
        var opening = AssistantTerminalTexts.Get("AssistantCannotHelp", culture);
        var closing = others.Select(key => Line(AssistantTerminalTexts.Get(key, culture))).ToArray();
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
