using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantSupportPolicy(
    IWhatsAppAssistantReader reader,
    IWhatsAppAssistantAgentReader agents,
    ISupportRequestChannel support)
{
    public static bool Handles(AssistantObservedProposal? proposal) =>
        proposal?.Payload is SupportRequestProposalPayload;

    public static bool HasActiveSupportCase(WhatsAppAssistantAgentRow? agent) =>
        agent is null
        || agent.SupportCaseActive
        || agent.Cases.Any(item => item.IsActive && item.Action.Kind == WhatsAppAssistantActionKind.SupportRequest);

    public static WhatsAppAssistantReplyRecord CaseRecord(WhatsAppAssistantAgentRow agent, string culture)
    {
        var own = agent.Cases.FirstOrDefault(item => item.IsActive && item.Action.Kind == WhatsAppAssistantActionKind.SupportRequest);
        return own is not null
            ? new(WhatsAppAssistantActionKind.SupportRequest, WhatsAppAssistantCaseSource.Own, own.Id, own.When, "", [], 1, 1)
            : new(WhatsAppAssistantActionKind.SupportRequest, WhatsAppAssistantCaseSource.Own, null, WhatsAppAssistantSupportText.Text("SupportCaseWhen", culture), "", [], 1, 1);
    }

    public async Task<Result<WhatsAppAssistantTerminalResponse?>> PrepareProposalAsync(
        WhatsAppAssistantReferenceRow reference,
        AssistantOperationResponse operation,
        AssistantChannelContext context,
        CancellationToken ct)
    {
        if (reference.Kind != WhatsAppAssistantRequestKind.Automatic)
        {
            return new WhatsAppAssistantTerminalResponse(operation.Proposal?.Id ?? reference.RequestId, null, context.Culture);
        }

        var proposals = WhatsAppAssistantReplyPolicy.Proposals(operation);
        if (proposals.Count == 0)
        {
            return WhatsAppAssistantErrors.InvalidProposal;
        }

        var agent = await agents.FindMainAsync(ct);
        if (proposals.Count > 1)
        {
            return ReplyNotAllowedHandOff(proposals[0].Id, agent, context.Culture);
        }

        if (proposals[0].Payload is not SupportRequestProposalPayload payload)
        {
            return WhatsAppAssistantErrors.InvalidProposal;
        }

        var single = proposals[0];
        var access = await support.FindAccessAsync(reference.SubjectUserId, ct);
        if (!access.IsEnabled || !access.CanRequest || access.ProposeCapability != single.Capability)
        {
            return WhatsAppAssistantErrors.Unavailable;
        }

        if (agent is not null && !HasActiveSupportCase(agent))
        {
            return ReplyNotAllowedHandOff(single.Id, agent, context.Culture);
        }

        var terminal = WhatsAppAssistantSupportText.FromProposal(reference.RequestId, single.Id, payload, photoCount: 0, context.Culture);
        if (terminal is null) return WhatsAppAssistantErrors.InvalidProposal;

        return agent is null
            ? terminal
            : terminal with { AssistantReplyJson = WhatsAppAssistantReplyRecordCodec.Serialize(CaseRecord(agent, context.Culture)) };
    }

    private static WhatsAppAssistantTerminalResponse ReplyNotAllowedHandOff(Guid proposalId, WhatsAppAssistantAgentRow? agent, string culture)
    {
        var handoffText = agent?.Profile.HandoffMessage.For(culture, agent.OriginalCulture) ?? "";
        var handoffRecord = new WhatsAppAssistantReplyRecord(
            WhatsAppAssistantActionKind.Handoff,
            WhatsAppAssistantCaseSource.Own,
            null,
            WhatsAppAssistantSupportText.Text("SupportCaseWhen", culture),
            "",
            [],
            1,
            1,
            "replyNotAllowed");
        return new WhatsAppAssistantTerminalResponse(proposalId, handoffText, culture)
        {
            HandOff = new("replyNotAllowed", ""),
            AssistantReplyJson = agent is null ? null : WhatsAppAssistantReplyRecordCodec.Serialize(handoffRecord),
        };
    }

    public async Task<WhatsAppAssistantSupportTapOutcome> ReplyTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken ct)
    {
        if (WhatsAppAssistantSupportReplyCodec.TryParseKind(tap.ReplyId, out var kindRequestId, out _))
        {
            if (await reader.FindChangeRequestAsync(contactId, ct) == kindRequestId)
            {
                return WhatsAppAssistantSupportTapOutcome.PassThrough;
            }

            var staleQuestion = await reader.FindAsync(contactId, kindRequestId, ct);
            if (staleQuestion is not { Kind: WhatsAppAssistantRequestKind.Automatic, State: WhatsAppAssistantRequestState.Sent })
            {
                return WhatsAppAssistantSupportTapOutcome.MarkOnly;
            }

            var questionCulture = WhatsAppAssistantSuggestionPolicy.Context(staleQuestion).Culture;
            return new(staleQuestion, WhatsAppAssistantSupportText.Text("AuthoringReplaced", questionCulture), questionCulture, null, StaleNotice: true);
        }

        if (!WhatsAppAssistantSupportReplyCodec.TryParse(tap.ReplyId, out var requestId, out var proposalId, out var action))
        {
            return WhatsAppAssistantSupportTapOutcome.MarkOnly;
        }

        var reference = await reader.FindAsync(contactId, requestId, ct);
        if (reference is not { Kind: WhatsAppAssistantRequestKind.Automatic, State: WhatsAppAssistantRequestState.Sent }
            || reference.ProposalId != proposalId)
        {
            return WhatsAppAssistantSupportTapOutcome.MarkOnly;
        }

        var culture = WhatsAppAssistantSuggestionPolicy.Context(reference).Culture;
        if (await reader.FindLatestSupportRequestAsync(contactId, ct) != requestId)
        {
            return new(reference, WhatsAppAssistantSupportText.Text("AuthoringReplaced", culture), culture, null, StaleNotice: true);
        }

        if (action == WhatsAppAssistantSupportReplyCodec.Change)
        {
            return new(reference, WhatsAppAssistantSupportText.Text("SupportChangePrompt", culture), culture, requestId, StaleNotice: false);
        }

        return WhatsAppAssistantSupportTapOutcome.MarkOnly;
    }
}

internal sealed record WhatsAppAssistantSupportTapOutcome(
    WhatsAppAssistantReferenceRow? Reference,
    string? Body,
    string Culture,
    Guid? ChangeRequestId,
    bool StaleNotice,
    bool LeaveUnprocessed = false)
{
    public static WhatsAppAssistantSupportTapOutcome PassThrough { get; } = new(null, null, "es", null, false, LeaveUnprocessed: true);
    public static WhatsAppAssistantSupportTapOutcome MarkOnly { get; } = new(null, null, "es", null, false);

    public override string ToString() => "WhatsAppAssistantSupportTapOutcome { Content = [REDACTED] }";
}
