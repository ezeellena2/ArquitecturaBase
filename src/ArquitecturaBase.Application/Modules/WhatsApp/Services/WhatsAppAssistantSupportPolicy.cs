using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantSupportPolicy(
    IWhatsAppAssistantReader reader,
    IWhatsAppAssistantAgentReader agents,
    ISupportRequestChannel support,
    IAssistantOperations operations,
    IPublicOrigin origin,
    TimeProvider clock,
    IPhoneNumberParser phoneNumbers,
    IWhatsAppSendQueue sendQueue)
{
    private const string ChannelOrigin = "whatsapp";

    public static bool Handles(AssistantObservedProposal? proposal) =>
        proposal?.Payload is SupportRequestProposalPayload;

    // The engine resolves the role from the exact sealed version. Access names the version for new turns.
    public static bool CanReview(SupportRequestAccess access, AssistantObservedProposal proposal) =>
        access is { IsEnabled: true, CanRequest: true, ProposeCapability: { } current }
        && proposal.Role == AssistantCapabilityRole.SupportRequest && proposal.Capability.Id == current.Id;

    public static bool HasActiveSupportCase(WhatsAppAssistantAgentRow? agent) =>
        agent is null
        || agent.SupportCaseActive
        || agent.Cases.Any(item => item.IsActive && item.Action.Kind == WhatsAppAssistantActionKind.SupportRequest);

    /// <summary>
    /// AB-352: with Derivar off nobody takes the conversation, so a support request asked with something else is what the turn closes with,
    /// in a conversation and in Probar. With Derivar allowed the mix stays as it came, and hands off (WhatsAppAssistantUnsentReplyPolicy).
    /// </summary>
    public static AssistantOperationResponse Alone(AssistantOperationResponse operation, WhatsAppAssistantAgentRow? agent) =>
        IsMixed(operation) && !WhatsAppAssistantHandoffPolicy.Allowed(agent) && operation.Proposals.First(Handles) is var request
            ? operation with { Proposal = request, Proposals = [request] } : operation;

    public static bool IsMixed(AssistantOperationResponse operation) => operation.Proposals.Count > 1 && operation.Proposals.Any(Handles);

    public static WhatsAppAssistantReplyRecord CaseRecord(WhatsAppAssistantAgentRow agent, string culture)
    {
        var own = agent.Cases.FirstOrDefault(item => item.IsActive && item.Action.Kind == WhatsAppAssistantActionKind.SupportRequest);
        return own is not null
            ? new(WhatsAppAssistantActionKind.SupportRequest, WhatsAppAssistantCaseSource.Own, own.Id, own.When, "", [], 1, 1)
            : new(WhatsAppAssistantActionKind.SupportRequest, WhatsAppAssistantCaseSource.Own, null, WhatsAppAssistantSupportText.Text("SupportCaseWhen", culture), "", [], 1, 1);
    }

    public async Task<(int MaxDocumentPages, bool CanProposeSupport)> FindDocumentSupportAsync(Guid subjectUserId, CancellationToken ct)
    {
        var agent = await agents.FindMainAsync(ct);
        var maxPages = agent?.Limits.MaxDocumentPages ?? WhatsAppAssistantAgentLimits.DefaultDocumentPages;
        if (!HasActiveSupportCase(agent))
        {
            return (maxPages, false);
        }

        var access = await support.FindAccessAsync(subjectUserId, ct);
        return (maxPages, access is { IsEnabled: true, CanRequest: true, ProposeCapability: not null });
    }

    public static IReadOnlyList<SupportRequestCaptureDescriptor> SelectCaptures(
        IReadOnlyList<WhatsAppSupportPhotoRow> photos,
        SupportRequestLimits limits)
    {
        if (photos.Count == 0 || limits.MaxCaptures <= 0 || limits.MaxCaptureBytes <= 0) return [];
        var seenHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selected = new List<SupportRequestCaptureDescriptor>(Math.Min(photos.Count, limits.MaxCaptures));
        foreach (var photo in photos)
        {
            if (photo.Size <= 0 || photo.Size > limits.MaxCaptureBytes) continue;
            if (!WhatsAppReceivedDocumentPreparationPolicy.TryParseKey(photo.StorageKey, out _, out var kind)
                || kind is not (StructuredDocumentKind.Jpeg or StructuredDocumentKind.Png))
            {
                continue;
            }

            if (!seenHashes.Add(photo.Sha256)) continue;
            selected.Add(new(photo.StorageKey, WhatsAppReceivedDocumentPreparationPolicy.MediaType(kind), photo.Size, photo.Sha256));
            if (selected.Count >= limits.MaxCaptures) break;
        }

        return selected;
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

        // Mixed with something else, the reply already decided what goes out (WhatsAppAssistantUnsentReplyPolicy): only the request alone gets here.
        if (WhatsAppAssistantReplyPolicy.Proposals(operation) is not [{ Payload: SupportRequestProposalPayload payload } single])
        {
            return WhatsAppAssistantErrors.InvalidProposal;
        }

        var agent = await agents.FindMainAsync(ct);
        var access = await support.FindAccessAsync(reference.SubjectUserId, ct);
        if (!CanReview(access, single) || !context.AllowedCapabilities.Contains(single.Capability))
        {
            return WhatsAppAssistantErrors.Unavailable;
        }

        if (agent is not null && !HasActiveSupportCase(agent))
        {
            return ReplyNotAllowedHandOff(single.Id, agent, context.Culture);
        }

        var photos = payload.IsComplete
            ? await reader.ListSupportPhotosAsync(reference.ContactId, reference.RequestId, reference.SourceMessageId, reference.PreviousRequestId, ct)
            : [];
        var captures = SelectCaptures(photos, access.Limits);
        var terminal = WhatsAppAssistantSupportText.FromProposal(reference.RequestId, single.Id, payload, captures.Count, context.Culture);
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

        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        var culture = context.Culture;
        if (await reader.FindLatestSupportRequestAsync(contactId, ct) != requestId)
        {
            return new(reference, WhatsAppAssistantSupportText.Text("AuthoringReplaced", culture), culture, null, StaleNotice: true);
        }

        if (action == WhatsAppAssistantSupportReplyCodec.Change)
        {
            return new(reference, WhatsAppAssistantSupportText.Text("SupportChangePrompt", culture), culture, requestId, StaleNotice: false);
        }

        if (!await reader.ExistsCurrentLinkAsync(reference, ct))
        {
            // H20: the number changed its account (or has none) since the proposal, so nothing is created; it hears it as without
            // permission. The service sends it to the number: the assistant's output belongs to the proposal's account and link.
            return new(reference, WhatsAppAssistantSupportText.Text("SupportNoPermission", culture), culture, null, StaleNotice: false,
                LinkChanged: true);
        }

        var failed = WhatsAppAssistantSupportText.Text("SupportNotCreated", culture);
        // Taps only arrive through the webhook, which does not start without Authentication:Issuer (WhatsAppInfrastructureRegistration).
        var publicOrigin = origin.Value
            ?? throw new InvalidOperationException("Authentication:Issuer, the public origin, is required to answer a support request.");
        var operation = await operations.GetAsync(context, requestId, ct);
        if (operation.IsFailure
            || WhatsAppAssistantReplyPolicy.Chosen(operation.Value, proposalId) is not { } proposal
            || proposal.Payload is not SupportRequestProposalPayload payload
            || !payload.IsComplete
            || !payload.TryGetKind(out var kind)
            || string.IsNullOrWhiteSpace(payload.Title)
            || string.IsNullOrWhiteSpace(payload.Description))
        {
            return new(reference, failed, culture, null, StaleNotice: false);
        }

        var access = await support.FindAccessAsync(reference.SubjectUserId, ct);
        if (!access.IsEnabled)
        {
            return new(reference, failed, culture, null, StaleNotice: false);
        }

        var photos = await reader.ListSupportPhotosAsync(contactId, requestId, reference.SourceMessageId, reference.PreviousRequestId, ct);
        var captures = SelectCaptures(photos, access.Limits);
        var created = await support.CreateAsync(new(
            reference.SubjectUserId,
            kind,
            payload.Title.Trim(),
            payload.Description.Trim(),
            ChannelOrigin,
            captures,
            proposalId), ct);

        var body = WhatsAppAssistantSupportText.FromCreationResult(
            created,
            culture,
            context.TimeZoneId,
            publicOrigin,
            clock.GetUtcNow());
        return new(reference, body, culture, null, StaleNotice: false);
    }

    /// <summary>
    /// H20: the notice of a «Crear pedido» whose number changed its account (or has none) since the proposal. The assistant's output
    /// belongs to the proposal's account and link, so the fixed text, without data, goes to the number as public instructions go, queued
    /// in the caller's unit of work. Nothing goes with an operator in charge, without a number or with the link unchanged; false only
    /// when the queue does not take it.
    /// </summary>
    public ValueTask<bool> QueueLinkChangedNoticeAsync(
        WhatsAppContact contact,
        WhatsAppAssistantSupportTapOutcome outcome,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contact);
        if (outcome is not { LinkChanged: true, Reference: { } reference, Body: { } notice }
            || contact.Mode != WhatsAppConversationMode.Assistant
            || (contact.UserId == reference.SubjectUserId && contact.LinkRevision == reference.LinkRevision)
            || contact.WaId is not { } waId
            || WhatsAppIds.Parse(phoneNumbers, waId) is not { IsSuccess: true } phone)
        {
            return ValueTask.FromResult(true);
        }

        return sendQueue.TryEnqueueAsync(new WhatsAppTextMessage(phone.Value, notice), cancellationToken);
    }
}

internal sealed record WhatsAppAssistantSupportTapOutcome(
    WhatsAppAssistantReferenceRow? Reference,
    string? Body,
    string Culture,
    Guid? ChangeRequestId,
    bool StaleNotice,
    bool LeaveUnprocessed = false,
    bool LinkChanged = false)
{
    public static WhatsAppAssistantSupportTapOutcome PassThrough { get; } = new(null, null, "es", null, false, LeaveUnprocessed: true);
    public static WhatsAppAssistantSupportTapOutcome MarkOnly { get; } = new(null, null, "es", null, false);

    public override string ToString() => "WhatsAppAssistantSupportTapOutcome { Content = [REDACTED] }";
}
