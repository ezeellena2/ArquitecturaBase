using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): what answers when a reply of the assistant cannot go out, the same in a conversation and in Probar. It asks for more
/// detail and the conversation stays with the assistant, unless something of the reply already went to a person: the person asked for one,
/// the business hands that off (a blocked topic, a case), or it is a data question or a support request (with Derivar off that request
/// goes out alone before it gets here: WhatsAppAssistantSupportPolicy.Alone). It decides without saving.
/// </summary>
internal static class WhatsAppAssistantUnsentReplyPolicy
{
    private static readonly Dictionary<string, string> NoFixedTexts = [];

    public static WhatsAppAssistantReplyPlan Answer(IReadOnlyList<AssistantObservedProposal> proposals, WhatsAppAssistantAgentRow agent, string culture,
        string failure)
    {
        // Asking for a person holds whatever came with it: it hands off, or the person is told that it cannot be done.
        if (proposals.FirstOrDefault(WhatsAppAssistantReplyPolicy.AsksForPerson) is { } person) return new(Alone(person, agent, culture));
        if (proposals.Any(proposal => proposal.Payload is AssistantReadProposal or SupportRequestProposalPayload))
            return HandOff(proposals, agent, culture, failure);
        var handoff = proposals.Select(proposal => Alone(proposal, agent, culture))
            .FirstOrDefault(steps => steps is [{ Record.Kind: WhatsAppAssistantActionKind.Handoff }]);
        return handoff is not null ? new(handoff) : MoreDetail(proposals, agent, culture, failure);
    }

    /// <summary>The conversation goes to a person with the reason, when the agent may hand off; otherwise the code's fixed text goes out.</summary>
    public static WhatsAppAssistantReplyPlan HandOff(IReadOnlyList<AssistantObservedProposal> proposals, WhatsAppAssistantAgentRow agent, string culture,
        string failure)
    {
        if (!WhatsAppAssistantHandoffPolicy.Allowed(agent)) return MoreDetail(proposals, agent, culture, failure);
        var first = First(proposals);
        var (source, caseId, title) = Own(first.Payload) ?? new(WhatsAppAssistantCaseSource.Fallback, null, null);
        return new([new(first.Id, new(WhatsAppAssistantActionKind.Handoff, source, caseId, title, "", [], 1, 1, failure),
            agent.Profile.HandoffMessage.For(culture, agent.OriginalCulture), null)]);
    }

    /// <summary>The fixed text of a code, with the case it takes the place of.</summary>
    public static WhatsAppAssistantReplyPlan FixedText(Guid id, string culture, string code, WhatsAppAssistantMatchedCase matched)
    {
        var key = code switch
        {
            "dailyReplyLimit" or WhatsAppAssistantReplyPolicy.OfferLimitCode => "AssistantLimitReached",
            "replyNotAllowed" or "replyTooLong" or "button" => "AssistantClarify",
            WhatsAppAssistantReplyPolicy.TurnLimitCode => "AssistantNarrower",
            // A person asked for during a conversed load: it cannot be done, which is not a failure.
            WhatsAppConversationalLoadTurnPolicy.PersonCode => "AssistantNoHandoff",
            _ => "AssistantRetry",
        };
        return new([new(id, new(WhatsAppAssistantActionKind.ExactText, matched.Source, matched.CaseId, matched.Title, "", [], 1, 1),
            AssistantTerminalTexts.Get(key, culture), null)]);
    }

    private static WhatsAppAssistantReplyPlan MoreDetail(IReadOnlyList<AssistantObservedProposal> proposals, WhatsAppAssistantAgentRow agent, string culture,
        string failure) => FixedText(First(proposals).Id, culture, failure, Matched(proposals, agent, culture));

    private static IReadOnlyList<WhatsAppAssistantReplyStep> Alone(AssistantObservedProposal proposal, WhatsAppAssistantAgentRow agent, string culture) =>
        WhatsAppAssistantReplyPolicy.Check([proposal], agent, culture, NoFixedTexts).Steps;

    private static AssistantObservedProposal First(IReadOnlyList<AssistantObservedProposal> proposals) =>
        proposals.FirstOrDefault(WhatsAppAssistantReplyPolicy.IsAgent) ?? proposals[0];

    // What matched the message, so neither the chat nor Probar says that no case did: a case of the business, the support case or a form.
    private static WhatsAppAssistantMatchedCase Matched(IReadOnlyList<AssistantObservedProposal> proposals, WhatsAppAssistantAgentRow agent, string culture)
    {
        if (proposals.Select(proposal => Own(proposal.Payload)).FirstOrDefault(own => own is not null) is { } matched) return matched;
        if (proposals.Any(WhatsAppAssistantSupportPolicy.Handles))
        {
            var support = WhatsAppAssistantSupportPolicy.CaseRecord(agent, culture);
            return new(support.CaseSource, support.CaseId, support.CaseTitle);
        }

        return new(proposals.All(WhatsAppAssistantReplyPolicy.IsAgent) ? WhatsAppAssistantCaseSource.Fallback : WhatsAppAssistantCaseSource.Form, null, null);
    }

    private static WhatsAppAssistantMatchedCase? Own(AssistantCapabilityPayload payload) => payload switch
    {
        WhatsAppAssistantReplyPayload { CaseSource: "own" } reply => new(WhatsAppAssistantCaseSource.Own, reply.CaseId, reply.CaseTitle),
        WhatsAppAssistantDraftPayload { CaseSource: "own" } draft => new(WhatsAppAssistantCaseSource.Own, draft.CaseId, draft.CaseTitle),
        _ => null,
    };
}

/// <summary>The case a fixed text takes the place of, for «Por qué respondió esto».</summary>
internal sealed record WhatsAppAssistantMatchedCase(WhatsAppAssistantCaseSource Source, Guid? CaseId, string? Title);
