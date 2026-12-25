using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>One action of a reply, ready to queue: what goes out (a saved text, a checked draft, a question with its buttons, the
/// handoff message) and its «Por qué respondió esto».</summary>
internal sealed record WhatsAppAssistantReplyStep(Guid ProposalId, WhatsAppAssistantReplyRecord Record, string? Text,
    IReadOnlyList<string>? Buttons);

/// <summary>The actions of a reply in their order, or the handoff that replaces them.</summary>
internal sealed record WhatsAppAssistantReplyPlan(IReadOnlyList<WhatsAppAssistantReplyStep> Steps);

/// <summary>
/// Casos del asistente (ADR 0021, point 5): the actions of an automatic reply are checked before they are queued. Each one follows
/// a case that still exists, is active and allowed, with the text saved now; a draft passes the length, the language and what the
/// business loaded; a handoff or «No responder» goes alone; and the replies of a conversation have their own daily limit. A reply
/// that does not pass sends nothing of its own (<see cref="WhatsAppAssistantUnsentReplyPolicy"/>). It prepares outside the unit of work and queues
/// inside the caller's, under its locks of the contact and the reference; it never saves.
/// </summary>
internal sealed class WhatsAppAssistantReplyPolicy(IWhatsAppAssistantAgentReader agents, IWhatsAppAssistantHistoryReader history,
    WhatsAppAssistantHandoffPolicy handoffs, IWhatsAppConversationRepository conversations, IWhatsAppAssistantRepository requests,
    IWhatsAppMessageRepository messages, TimeProvider clock, WhatsAppAssistantCannotHelpPolicy cannotHelp)
{
    private static readonly AssistantCapabilityReference Knowledge = new(WhatsAppAssistantAgentCapabilitySource.KnowledgeId, 1);

    /// <summary>Ráfagas: how long the person has to stay quiet before the turn, and the most a burst waits since its first message.</summary>
    public static readonly TimeSpan BurstQuiet = WhatsAppAssistantAgentLimits.BurstQuiet;
    public static readonly TimeSpan BurstLimit = WhatsAppAssistantAgentLimits.BurstLimit;

    /// <summary>
    /// Ráfagas (Casos del asistente): with an agent, the turn waits while the person is still writing, 4 s without a new message and
    /// at most 15 s since the first one of the burst, so it answers the whole burst (the history brings it). Without an agent the
    /// assistant answers as before.
    /// </summary>
    /// <summary>
    /// AB-338, E4: with an agent, a load's turn reads every message the person wrote since the last answer, as the general turn reads
    /// them in its history: their texts, one per line, up to the latest. Null without an agent or with only the latest.
    /// </summary>
    public async Task<string?> BurstTextAsync(Guid contactId, DateTime latestUtc, CancellationToken ct)
    {
        if (await agents.FindMainAsync(ct) is null) return null;
        var queuedUtc = await history.FindLastQueuedOutboundAtUtcAsync(contactId, ct);
        var sinceUtc = queuedUtc is { } cut && cut > latestUtc.AddDays(-1) ? cut : latestUtc.AddDays(-1);
        var recent = await history.ListMessagesAsync(contactId, sinceUtc, BurstMessages, ct);
        var texts = new List<string>();
        foreach (var message in recent.Where(message => message.OccurredAtUtc <= latestUtc).Reverse())
        {
            if (queuedUtc is { } lastQueued && message.OccurredAtUtc <= lastQueued) break;
            if (message.Direction != WhatsAppMessageDirection.Inbound) break;
            if (message.ReplyId?.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, StringComparison.Ordinal) == true) continue;
            if (!string.IsNullOrWhiteSpace(message.Body)) texts.Insert(0, message.Body);
        }
        return texts.Count > 1 ? string.Join('\n', texts) : null;
    }

    // The most messages of a burst a load's turn reads, as the history of the general turn.
    private const int BurstMessages = 10;

    public async Task<bool> WaitsForBurstAsync(Guid contactId, DateTime latestUtc, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (nowUtc - latestUtc >= BurstQuiet || await agents.FindMainAsync(ct) is null) return false;
        var startUtc = await history.FindBurstStartAsync(contactId, ct) ?? latestUtc;
        return nowUtc - (startUtc < latestUtc ? startUtc : latestUtc) < BurstLimit;
    }

    /// <summary>
    /// Whether the operation answers with the agent's proposals (a text, buttons, a handoff, «No responder» or a draft). Several
    /// proposals are a reply too: a form goes alone, so a reply that mixes one with others does not pass.
    /// </summary>
    public static bool Handles(AssistantOperationResponse operation) =>
        operation.State == "completed" && (Proposals(operation).Any(IsAgent) || Proposals(operation).Count > 1);

    public static bool IsAgent(AssistantObservedProposal proposal) => IsReply(proposal.Capability) || IsDraft(proposal.Capability) ||
        proposal.Capability == AssistantReadProposal.Reference;

    // I4: both versions close here: the offered one, and the first for the turns that were sealed with it.
    private static bool IsReply(AssistantCapabilityReference capability) =>
        capability is { Id: WhatsAppAssistantAgentCapabilitySource.ReplyId, Version: 1 or 2 };

    private static bool IsDraft(AssistantCapabilityReference capability) =>
        capability is { Id: WhatsAppAssistantAgentCapabilitySource.DraftId, Version: 1 or 2 };

    public static IReadOnlyList<AssistantObservedProposal> Proposals(AssistantOperationResponse operation) =>
        operation.Proposals.Count != 0 ? operation.Proposals : operation.Proposal is { } proposal ? [proposal] : [];

    /// <summary>
    /// The actions of the agent's proposals, checked against the agent as it is saved now, in their order; or the code of what did
    /// not pass. The daily limit is the caller's: a conversation counts it, Probar does not spend it. So are the
    /// fixed texts of a message without a case (<see cref="WhatsAppAssistantCannotHelpPolicy"/>), which go out as exact texts.
    /// </summary>
    public static (IReadOnlyList<WhatsAppAssistantReplyStep> Steps, string? Failure) Check(IReadOnlyList<AssistantObservedProposal> proposals,
        WhatsAppAssistantAgentRow agent, string culture, IReadOnlyDictionary<string, string> fixedTexts)
    {
        proposals = Once(proposals);
        var steps = new List<WhatsAppAssistantReplyStep>();
        string? failure = null;
        foreach (var (proposal, index) in proposals.Select((proposal, index) => (proposal, index)))
        {
            var step = proposal.Payload switch
            {
                WhatsAppAssistantReplyPayload reply when WhatsAppAssistantCannotHelpPolicy.Handles(proposal) =>
                    fixedTexts.TryGetValue(reply.Kind, out var text) ? FixedText(proposal.Id, reply.Reason, text) : null,
                WhatsAppAssistantReplyPayload reply when IsReply(proposal.Capability) => FromReply(proposal, reply, agent, culture),
                WhatsAppAssistantDraftPayload draft when IsDraft(proposal.Capability) => FromDraft(proposal, draft, agent, culture, out failure),
                _ => null,
            };
            if (step is null)
            {
                failure ??= "replyNotAllowed";
                break;
            }

            steps.Add(step with { Record = step.Record with { Ordinal = index + 1, Count = proposals.Count } });
        }

        // A handoff or «No responder» is the whole reply.
        if (failure is null && steps.Count > 1 && steps.Any(step => step.Record.Kind is WhatsAppAssistantActionKind.Handoff or WhatsAppAssistantActionKind.NoReply))
            failure = "replyNotAllowed";
        return (steps, failure);
    }

    // The list of what the person can use goes out once: «I cannot answer that» stays when a greeting came too, because it answers
    // something. A person asked for twice is asked once, and asking for one with only these texts is the whole reply.
    private static IReadOnlyList<AssistantObservedProposal> Once(IReadOnlyList<AssistantObservedProposal> proposals)
    {
        static bool CannotHelp(AssistantObservedProposal proposal) => proposal.Payload is WhatsAppAssistantReplyPayload { Kind: WhatsAppAssistantReplyPayload.CannotHelp };
        if (Silent(proposals) is { } silent) return [silent];
        var person = proposals.FirstOrDefault(AsksForPerson);
        if (person is not null && proposals.All(proposal => AsksForPerson(proposal) || WhatsAppAssistantCannotHelpPolicy.Handles(proposal))) return [person];
        var list = proposals.Where(WhatsAppAssistantCannotHelpPolicy.Handles).ToArray();
        var kept = list.FirstOrDefault(CannotHelp) ?? list.FirstOrDefault();
        return [.. proposals.Where(proposal => WhatsAppAssistantCannotHelpPolicy.Handles(proposal) ? proposal == kept : !AsksForPerson(proposal) || proposal == person)];
    }

    // «No responder» repeated, or with only those fixed texts: a case of the business that says it stays silent; what the model marks
    // without a case gives way to the text that answers something (Settle leaves it out before).
    private static AssistantObservedProposal? Silent(IReadOnlyList<AssistantObservedProposal> proposals)
    {
        var silent = proposals.Where(IsNoReply).ToArray();
        if (silent.Length == 0 || !proposals.All(proposal => IsNoReply(proposal) || WhatsAppAssistantCannotHelpPolicy.Handles(proposal))) return null;
        return silent.FirstOrDefault(IsNoReplyCase)
            ?? (silent.Length == proposals.Count ? silent[0] : null);
    }

    private static bool IsNoReply(AssistantObservedProposal proposal) =>
        IsReply(proposal.Capability) && proposal.Payload is WhatsAppAssistantReplyPayload { Kind: "noReply" };

    private static bool IsNoReplyCase(AssistantObservedProposal proposal) =>
        IsNoReply(proposal) && proposal.Payload is WhatsAppAssistantReplyPayload { CaseSource: "own" };

    private static bool IsGreeting(AssistantObservedProposal proposal) => WhatsAppAssistantCannotHelpPolicy.Handles(proposal)
        && proposal.Payload is WhatsAppAssistantReplyPayload { Kind: WhatsAppAssistantReplyPayload.Greeting };

    public static bool AsksForPerson(AssistantObservedProposal proposal) =>
        proposal.Capability is { Id: WhatsAppAssistantAgentCapabilitySource.ReplyId, Version: 2 } && proposal.Payload is WhatsAppAssistantReplyPayload
            { Kind: "handoff", HandoffReasonCode: WhatsAppAssistantReplyPayload.Requested, CaseSource: "fallback", CaseId: null };

    private static WhatsAppAssistantReplyStep FixedText(Guid proposalId, string reason, string text) => new(proposalId,
        new(WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantCaseSource.Fallback, null, null, reason, [], 1, 1), text, null);

    /// <summary>The code of a handoff because the engine did not answer (H5): «El asistente no pudo responder».</summary>
    public const string AssistantFailedCode = "assistantFailed";

    /// <summary>The code of a handoff because a form went over the day's offers (O36): «Llegó al tope de ofrecimientos del día».</summary>
    public const string OfferLimitCode = "dailyOfferLimit";

    /// <summary>AB-432: the engine's turn went over its limits, so the person is asked for a narrower question.</summary>
    public const string TurnLimitCode = "turnLimit";

    /// <summary>
    /// H5: whether a person answers because the engine did not: it failed, could not tell or expired, or it refused the request for
    /// good. What is pending or can be retried does not, nor a suggestion after a capture, which nobody asked. A NotFound hands off
    /// only in a continuation: the engine cannot continue the operation it continues (gone, or of another conversation), and every
    /// round would get the same answer. A request that stops being valid while it waits (the 24-hour window closed) hands off when the
    /// processor finds it (<see cref="WaitedInVain"/>).
    /// </summary>
    public static bool EngineFailed(WhatsAppAssistantReferenceRow reference, Result<AssistantOperationResponse> outcome) =>
        reference is { Kind: WhatsAppAssistantRequestKind.Automatic, SourceRecordId: null }
        && (outcome.IsFailure && (outcome.Error.Type != ErrorType.NotFound || reference.PreviousRequestId is not null)
                && !WhatsAppReceivedDocumentReadingPolicy.IsRetryable(outcome.Error)
            || outcome.IsSuccess && outcome.Value.State is "failed" or "expired" or "uncertain");

    /// <summary>
    /// H5: a pending request of the person's message that stopped being valid while it waited for the engine (the 24-hour window
    /// closed, or the person's account changed) in the same conversation, which it still opens: a person answers.
    /// </summary>
    public static bool WaitedInVain(WhatsAppContact contact, WhatsAppAssistantReferenceRow reference) =>
        reference is { Kind: WhatsAppAssistantRequestKind.Automatic, SourceRecordId: null, State: WhatsAppAssistantRequestState.Pending }
        && WhatsAppAssistantAccessPolicy.InSameConversation(contact, reference);

    /// <summary>
    /// H5: the conversation goes to a person with the profile's message, as a reply that does not pass, in the caller's unit of work
    /// and under its locks of the contact and the reference. The reference stays Blocked; the message carries why, or the reference
    /// keeps it for the chat when nothing goes out (without an agent, its message or the 24-hour window).
    /// </summary>
    public Task HandOffFailureAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct) =>
        HandOffAsync(contact, row, AssistantFailedCode, ct);

    /// <summary>
    /// H5 since AB-432 (2026-12-21): the engine did not answer the person's message. With an agent the conversation stays with the
    /// assistant even when it may hand off: a failure is no reason for a person to take it. While the window is open the person gets
    /// the retry notice, or is asked for a narrower question when the turn went over its limits, and may write again; past it the
    /// request ends without a reply. Without an agent nothing answers automatically, so a person still does.
    /// </summary>
    public async Task AnswerEngineFailureAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string? failureCode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(row);
        if (await agents.FindMainAsync(ct) is null)
        {
            await HandOffAsync(contact, row, AssistantFailedCode, ct);
            return;
        }
        await KeepAsync(contact, row, failureCode == AssistantOperationFailures.LimitExceeded ? TurnLimitCode : AssistantFailedCode, ct);
    }

    /// <summary>
    /// O36 (2026-11-21): the form the person's message asked for is over the day's offers (the agent's limit, TO1-A), so it does not go
    /// out and a person answers, as with the daily replies: the same handoff as <see cref="HandOffFailureAsync"/> with its own code.
    /// </summary>
    public Task HandOffOfferLimitAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct) =>
        HandOffAsync(contact, row, OfferLimitCode, ct);

    /// <summary>AB-338: a load's turn hands off with its own code (CC-D7's cap, or the person asked for a person); the load pauses in view.</summary>
    public Task HandOffLoadAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string code, CancellationToken ct) =>
        HandOffAsync(contact, row, code, ct);

    private async Task HandOffAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string code, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(row);
        var agent = await agents.FindMainAsync(ct);
        var culture = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)).Culture;
        if (!WhatsAppAssistantHandoffPolicy.Allowed(agent))
        {
            await KeepAsync(contact, row, code, ct);
            return;
        }
        var why = WhatsAppAssistantReplyRecordCodec.Serialize(new(WhatsAppAssistantActionKind.Handoff, WhatsAppAssistantCaseSource.Fallback, null, null,
            "", [], 1, 1, code));
        var outgoing = await handoffs.HandOffAsync(contact, row.SubjectUserId, row.RequestId, code, null,
            agent is null ? null : agent.Profile.HandoffMessage.For(culture, agent.OriginalCulture), ct);
        if (outgoing is not null) outgoing.ExplainAssistantReply(why);
        else if (!row.RecordOutcome(why)) throw new InvalidOperationException("A failed request could not record why it handed off.");
        if (!row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime)) throw new InvalidOperationException("A failed request could not finish.");
    }

    // The conversation stays with the assistant, unmarked: the notice of the code goes out while it may (Asistente, not a request
    // that always answers, the window open), or the request ends without a reply.
    private async Task KeepAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string code, CancellationToken ct)
    {
        var culture = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row)).Culture;
        if (contact.Mode == WhatsAppConversationMode.Assistant && !row.IsAlways
            && WhatsAppChatService.IsReplyWindowOpen(contact, clock.GetUtcNow().UtcDateTime)
            && (await ApplyAsync(contact, row, WhatsAppAssistantUnsentReplyPolicy.FixedText(row.RequestId, culture, code, Matched(code)), ct)).IsSuccess) return;
        if (!row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime))
            throw new InvalidOperationException("A failed request could not finish.");
    }

    // When the engine did not answer nobody knows whether a case matched; a load, or a form over the day's offers, is of a form.
    private static WhatsAppAssistantMatchedCase Matched(string code) =>
        new(code is AssistantFailedCode or TurnLimitCode ? WhatsAppAssistantCaseSource.Fallback : WhatsAppAssistantCaseSource.Form, null, null);

    public static int Replies(IReadOnlyList<WhatsAppAssistantReplyStep> steps) => steps.Count(step => step.Record.Kind
        is WhatsAppAssistantActionKind.ExactText or WhatsAppAssistantActionKind.DraftedReply or WhatsAppAssistantActionKind.AskButtons);

    /// <summary>
    /// What a turn closes with, before anything looks at its proposals (AB-352): what came with a «No responder» or the fixed greeting as
    /// if it had come alone, and a support request alone when it came with something else and Derivar is off.
    /// </summary>
    public static AssistantOperationResponse Settle(AssistantOperationResponse operation, WhatsAppAssistantAgentRow? agent) =>
        WhatsAppAssistantSupportPolicy.Alone(WithoutCourtesies(operation), agent);

    public async Task<Result<AssistantOperationResponse>> SettleAsync(Result<AssistantOperationResponse> outcome, CancellationToken ct) =>
        outcome.IsFailure ? outcome
            : Settle(outcome.Value, WhatsAppAssistantSupportPolicy.IsMixed(outcome.Value) ? await agents.FindMainAsync(ct) : null);

    /// <summary>The proposal a button names: what the turn closed with is not always the first one the operation keeps (<see cref="Settle"/>).</summary>
    public static AssistantObservedProposal? Chosen(AssistantOperationResponse operation, Guid proposalId) =>
        Proposals(operation).FirstOrDefault(proposal => proposal.Id == proposalId);

    // «No responder» and the fixed greeting, which is only for who only greets, give way to what the assistant can do. With only the fixed
    // texts, a case of the business stays and Silent keeps it; what the model marks without a case gives way to them. A draft without a
    // case goes out: only the model knows whether it answers or says that it does not know.
    private static AssistantOperationResponse WithoutCourtesies(AssistantOperationResponse operation)
    {
        var onlyTexts = operation.Proposals.All(proposal => IsNoReply(proposal) || WhatsAppAssistantCannotHelpPolicy.Handles(proposal));
        if (onlyTexts && operation.Proposals.Any(IsNoReplyCase)) return operation;
        AssistantObservedProposal[] rest = [.. operation.Proposals.Where(proposal => !IsNoReply(proposal) && (onlyTexts || !IsGreeting(proposal)))];
        return rest.Length == 0 || rest.Length == operation.Proposals.Count ? operation : operation with { Proposal = rest[0], Proposals = rest };
    }

    public async Task<Result<WhatsAppAssistantReplyPlan>> PrepareAsync(WhatsAppAssistantReferenceRow reference, AssistantOperationResponse operation,
        CancellationToken ct)
    {
        var proposals = Proposals(operation);
        if (reference.Kind != WhatsAppAssistantRequestKind.Automatic || operation.RequestId != reference.RequestId || operation.Provenance is null
            || proposals.Count is 0 or > WhatsAppAssistantRequest.MaxActions) return WhatsAppAssistantErrors.InvalidProposal;
        if (await agents.FindMainAsync(ct) is not { } agent) return WhatsAppAssistantErrors.Unavailable;
        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        // A form or a question about which form goes alone: mixed with other actions, nothing of the reply goes out.
        var (steps, failure) = proposals.All(IsAgent)
            ? Check(proposals, agent, context.Culture, await cannotHelp.ListTextsAsync(proposals, context, ct))
            : ([], "replyNotAllowed");
        if (proposals is [{ Payload: AssistantReadProposal read } selected] && selected.Capability == AssistantReadProposal.Reference)
        {
            if (context.ChannelId != "whatsapp-assistant" || reference.AttachmentMessageId is not null || context.ActorUserId != context.SubjectUserId ||
                context.ActorUserId != reference.SubjectUserId || context.ActorUserId != reference.ActorUserId ||
                !context.AllowedCapabilities.Contains(selected.Capability) || operation.Provenance.ChannelId != context.ChannelId ||
                cannotHelp.PersonalReads is not { } owner) return WhatsAppAssistantErrors.Forbidden;
            if (agent.Limits.AllowedActions.Contains(WhatsAppAssistantActionKind.DraftedReply) &&
                operation.PersonalAnswer is { Text.Length: > 0 and <= WhatsAppMessage.MaxBodyLength } answer &&
                await owner.CanDeliverAsync(context, read, ct))
            {
                steps = [new(selected.Id, new(WhatsAppAssistantActionKind.DraftedReply, WhatsAppAssistantCaseSource.Fallback,
                    null, null, "", [selected.Capability.Id], 1, 1) { PersonalRead = read },
                    answer.Text, null)];
                failure = null;
            }
        }
        var plan = failure is null ? new WhatsAppAssistantReplyPlan(steps) : WhatsAppAssistantUnsentReplyPolicy.Answer(proposals, agent, context.Culture, failure);
        return await FitsDayAsync(reference.ContactId, context.TimeZoneId, Replies(plan.Steps), agent, ct)
            ? plan
            : WhatsAppAssistantUnsentReplyPolicy.HandOff(proposals, agent, context.Culture, "dailyReplyLimit");
    }

    // The daily replies count what goes out in the end, also the text that asks for more detail (criterion 7 of CO4-B).
    private async Task<bool> FitsDayAsync(Guid contactId, string timeZoneId, int replies, WhatsAppAssistantAgentRow agent, CancellationToken ct)
    {
        if (replies == 0) return true;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var dayStartUtc = BusinessDay.StartUtc(BusinessDay.LocalDay(clock.GetUtcNow(), zone), zone);
        return await history.CountRepliesAsync(contactId, dayStartUtc, ct) + replies <= agent.Limits.DailyReplyLimit;
    }

    public async Task<Result> ApplyAsync(WhatsAppContact contact, WhatsAppAssistantRequest first, WhatsAppAssistantReplyPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(plan);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        // Everything is checked before anything changes: a reply goes out whole or not at all.
        if (first.Kind != WhatsAppAssistantRequestKind.Automatic || first.ActionOrdinal != 0 || first.State != WhatsAppAssistantRequestState.Pending
            || nowUtc >= first.ContentExpiresAtUtc || first.ContactId != contact.Id || contact.WaId is not { } waId
            || plan.Steps.Count is 0 or > WhatsAppAssistantRequest.MaxActions
            || plan.Steps.Any(step => step.Record.Kind switch
            {
                WhatsAppAssistantActionKind.ExactText or WhatsAppAssistantActionKind.DraftedReply => string.IsNullOrWhiteSpace(step.Text),
                WhatsAppAssistantActionKind.AskButtons => string.IsNullOrWhiteSpace(step.Text) || step.Buttons is not { Count: >= 1 and <= 3 },
                WhatsAppAssistantActionKind.Handoff or WhatsAppAssistantActionKind.NoReply => plan.Steps.Count > 1,
                _ => true,
            }))
            return WhatsAppAssistantErrors.StateConflict;
        // AB-338, CC-D6: after the note of a load cancelled with words, the same message's reply goes after it.
        var taken = plan.Steps.Count > 1 ? await requests.CountActionsAsync(first.ContactId, first.SourceMessageId, ct) : 0;
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            var row = first;
            if (index > 0)
            {
                row = WhatsAppAssistantRequest.CreateAction(first, Guid.CreateVersion7(), taken + index, nowUtc, taken);
                requests.Add(row);
            }

            var record = WhatsAppAssistantReplyRecordCodec.Serialize(step.Record);
            // H6: the queue sends by RequestedAtUtc and then by Id, a Guid v7 that is random within a millisecond: each action adds its
            // place in milliseconds, as «Seguir sin ubicación» does, so a reply goes out in the model's order.
            var requestedAtUtc = nowUtc.AddMilliseconds(index);
            WhatsAppOutgoingMessage? outgoing = step.Record.Kind switch
            {
                WhatsAppAssistantActionKind.ExactText or WhatsAppAssistantActionKind.DraftedReply => WhatsAppOutgoingMessage.CreateAssistantText(
                    row.SubjectUserId, contact.Id, row.RequestId, step.Text!, requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                WhatsAppAssistantActionKind.AskButtons => WhatsAppOutgoingMessage.CreateAssistantQuickReplies(row.SubjectUserId, contact.Id, row.RequestId,
                    step.Text!, [.. step.Buttons!.Select((title, button) => new WhatsAppOutgoingQuickReply(
                        WhatsAppAssistantCaseButtonCodec.Encode(row.RequestId, button), title, 0))],
                    requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                _ => null,
            };
            if (outgoing is not null) conversations.Add(outgoing);
            else if (step.Record.Kind == WhatsAppAssistantActionKind.Handoff)
                outgoing = await handoffs.HandOffAsync(contact, row.SubjectUserId, row.RequestId, step.Record.HandoffReasonCode ?? "case",
                    step.Record.HandoffReason, step.Text, ct);
            // After the checks above these cannot fail; if one did, it is a bug and the whole unit of work rolls back.
            if (outgoing is null)
            {
                // «No responder», or a handoff whose message could not go out: the chat shows it as a line, from the reference.
                if (!row.RecordOutcome(record) || !row.FinishWithoutReply(false, nowUtc))
                    throw new InvalidOperationException("A checked reply could not record its outcome.");
                continue;
            }

            outgoing.ExplainAssistantReply(record);
            if (!row.Ready(step.ProposalId, null, nowUtc) || !row.Accept(outgoing.Id, Fingerprint(row.RequestId, step.ProposalId), null, nowUtc))
                throw new InvalidOperationException("A checked reply could not be queued.");
        }

        return Result.Success();
    }

    /// <summary>
    /// A tap on a button of a case's question, inside the caller's unit of work and under its lock of the contact. A fixed text or a
    /// handoff is answered here with a reference of its own, and the tap is marked in the same commit. A button that sends a form
    /// returns false: the tap stays a message (its title) that the assistant interprets with the case in its read.
    /// </summary>
    public async Task<bool> ApplyTapAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contact);
        ArgumentNullException.ThrowIfNull(tap);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var message = await messages.GetInboundAsync(tap.WaMessageId, ct);
        if (message?.Id != tap.Id || message.ContactId != contact.Id) return false;
        var original = WhatsAppAssistantCaseButtonCodec.TryParse(tap.ReplyId, out var requestId, out var index)
            ? await requests.GetByRequestAsync(requestId, ct) : null;
        var outgoing = original?.OutgoingId is { } outgoingId ? await conversations.GetOutgoingAsync(outgoingId, ct) : null;
        var sent = outgoing?.QuickReplies.SingleOrDefault(reply => reply.Id == tap.ReplyId);
        var record = WhatsAppAssistantReplyRecordCodec.Parse(outgoing?.AssistantReplyJson);
        var agent = await agents.FindMainAsync(ct);
        // A tap that is not on a question of the agent, or that comes when the conversation is not the assistant's, is only marked.
        if (original is not { Kind: WhatsAppAssistantRequestKind.Automatic, ActorUserId: { } actor, ContextJson: { } contextJson, ProposalId: { } proposalId }
            || original.ContactId != contact.Id || outgoing?.Origin != WhatsAppMessageOrigin.Assistant || sent is null
            || record is not { Kind: WhatsAppAssistantActionKind.AskButtons, CaseId: { } caseId } || agent is null
            || contact.Mode != WhatsAppConversationMode.Assistant || contact.UserId != original.SubjectUserId || contact.LinkRevision != original.LinkRevision
            || contact.WaId is not { } waId || await requests.GetBySourceAsync(contact.Id, tap.Id, WhatsAppAssistantRequestKind.Automatic, ct) is not null)
        {
            message.MarkAssistantProcessed(nowUtc);
            return true;
        }

        var culture = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(original)).Culture;
        var button = agent.Cases.SingleOrDefault(item => item.Id == caseId && item.IsActive)?.Action.Buttons?.ElementAtOrDefault(index);
        // The case changed after the question went out: what the button does now is not what the person saw, so a person answers.
        var current = button is not null && button.Title.For(culture, agent.OriginalCulture) == sent.Title ? button : null;
        if (current?.Destination == WhatsAppAssistantButtonDestination.SendForm) return false;
        message.MarkAssistantProcessed(nowUtc);
        var text = current?.Destination == WhatsAppAssistantButtonDestination.ExactText ? current.Text?.For(culture, agent.OriginalCulture) : null;
        string? code = text is null ? "button" : null;
        if (text is not null)
        {
            var zoneId = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(original)).TimeZoneId;
            if (!await FitsDayAsync(contact.Id, zoneId, 1, agent, ct)) (text, code) = (null, "dailyReplyLimit");
        }

        var row = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, tap.Id, actor, original.SubjectUserId, WhatsAppAssistantRequestKind.Automatic,
            contact.ModeRevision, contact.LinkRevision, contextJson, nowUtc, nowUtc.AddDays(1));
        requests.Add(row);
        if (text is null && !WhatsAppAssistantHandoffPolicy.Allowed(agent))
            return (await ApplyAsync(contact, row, WhatsAppAssistantUnsentReplyPolicy.FixedText(row.RequestId, culture, code!,
                new(WhatsAppAssistantCaseSource.Own, caseId, record.CaseTitle)), ct)).IsSuccess;
        var why = WhatsAppAssistantReplyRecordCodec.Serialize(new(text is null ? WhatsAppAssistantActionKind.Handoff : WhatsAppAssistantActionKind.ExactText,
            WhatsAppAssistantCaseSource.Own, caseId, record.CaseTitle, "", [], 1, 1, code, code == "button" ? sent.Title : null, sent.Title));
        var reply = text is not null
            ? WhatsAppOutgoingMessage.CreateAssistantText(row.SubjectUserId, contact.Id, row.RequestId, text, nowUtc, contact.LinkRevision, waId, row.ModeRevision)
            : await handoffs.HandOffAsync(contact, row.SubjectUserId, row.RequestId, code!, code == "button" ? sent.Title : null,
                agent.Profile.HandoffMessage.For(culture, agent.OriginalCulture), ct);
        if (reply is null)
        {
            if (!row.RecordOutcome(why) || !row.FinishWithoutReply(false, nowUtc)) throw new InvalidOperationException("A tap could not record its outcome.");
            return true;
        }

        if (text is not null) conversations.Add(reply);
        reply.ExplainAssistantReply(why);
        if (!row.Ready(proposalId, null, nowUtc) || !row.Accept(reply.Id, Fingerprint(row.RequestId, proposalId), null, nowUtc))
            throw new InvalidOperationException("A tap could not be answered.");
        return true;
    }

    private static WhatsAppAssistantReplyStep? FromReply(AssistantObservedProposal proposal, WhatsAppAssistantReplyPayload reply, WhatsAppAssistantAgentRow agent,
        string culture)
    {
        var proposalId = proposal.Id;
        // Asked for a person with handoff turned off: the person is told, and the assistant goes on.
        if (AsksForPerson(proposal) && !WhatsAppAssistantHandoffPolicy.Allowed(agent))
            return FixedText(proposalId, reply.Reason, AssistantTerminalTexts.Get("AssistantNoHandoff", culture));
        if (reply.Kind == "handoff" && !WhatsAppAssistantHandoffPolicy.Allowed(agent)) return null;
        if (Case(reply.CaseSource, reply.CaseId, agent) is not { } found) return null;
        var (source, caseId, title, action) = found;
        var handoffMessage = agent.Profile.HandoffMessage.For(culture, agent.OriginalCulture);
        // A button without a title in this language takes the original one; the domain keeps the original required.
        var titles = (action.Buttons ?? []).Select(button => button.Title.For(culture, agent.OriginalCulture)).OfType<string>()
            .Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
        WhatsAppAssistantReplyRecord Record(WhatsAppAssistantActionKind kind, string? code = null, string? handoffReason = null) =>
            new(kind, source, caseId, title, reply.Reason, [], 1, 1, code, handoffReason);
        // What goes out is the business's text as it is saved now, never the text the model saw.
        return reply.Kind switch
        {
            "exactText" when action.Kind == WhatsAppAssistantActionKind.ExactText && action.Text?.For(culture, agent.OriginalCulture) is { } text =>
                new(proposalId, Record(WhatsAppAssistantActionKind.ExactText), text, null),
            "askButtons" when action.Kind == WhatsAppAssistantActionKind.AskButtons && action.Question?.For(culture, agent.OriginalCulture) is { } question
                && titles.Length is >= 1 and <= 3 && titles.Length == action.Buttons!.Count =>
                new(proposalId, Record(WhatsAppAssistantActionKind.AskButtons), question, titles),
            "handoff" when reply.HandoffReasonCode == "case" && action.Kind == WhatsAppAssistantActionKind.Handoff =>
                new(proposalId, Record(WhatsAppAssistantActionKind.Handoff, "case", action.HandoffReason), handoffMessage, null),
            // «unknown» left with the first version, which still closes the turns sealed with it.
            "handoff" when reply.HandoffReasonCode == "blockedTopic" || proposal.Capability.Version == 1 && reply.HandoffReasonCode == "unknown"
                || AsksForPerson(proposal) =>
                new(proposalId, Record(WhatsAppAssistantActionKind.Handoff, reply.HandoffReasonCode), handoffMessage, null),
            "noReply" when action.Kind == WhatsAppAssistantActionKind.NoReply => new(proposalId, Record(WhatsAppAssistantActionKind.NoReply), null, null),
            _ => null,
        };
    }

    private static WhatsAppAssistantReplyStep? FromDraft(AssistantObservedProposal proposal, WhatsAppAssistantDraftPayload draft, WhatsAppAssistantAgentRow agent,
        string culture, out string? failure)
    {
        failure = null;
        if (draft.Problems.Count > 0 || Case(draft.CaseSource, draft.CaseId, agent, draftsWithoutCase: proposal.Capability.Version == 2) is not { } found
            || found.Action.Kind != WhatsAppAssistantActionKind.DraftedReply) return null;
        var (source, caseId, title, action) = found;
        // The facts the model read in its turn, plus what the business wrote: what the text may name.
        var facts = proposal.ObservedReads.Where(read => read.TurnId == proposal.TurnId && read.Capability == Knowledge)
            .Select(read => read.Payload).OfType<WhatsAppAssistantKnowledgePayload>().SelectMany(read => read.Facts).Select(fact => fact.Text);
        var problems = WhatsAppDraftedReplyPolicy.Problems(draft.Text, culture, agent.Limits.MaxReplyLength,
            facts.Concat([agent.Profile.Name, agent.Profile.Introduction, agent.Profile.Does, action.Instructions ?? ""]));
        if (problems.Count > 0)
        {
            failure = problems.Contains("tooLong") ? "replyTooLong" : "replyNotAllowed";
            return null;
        }

        return new(proposal.Id, new(WhatsAppAssistantActionKind.DraftedReply, source, caseId, title, draft.Reason, draft.Used, 1, 1), draft.Text.Trim(), null);
    }

    private static (WhatsAppAssistantCaseSource Source, Guid? CaseId, string? Title, WhatsAppAssistantAction Action)? Case(string source, Guid? caseId,
        WhatsAppAssistantAgentRow agent, bool draftsWithoutCase = false)
    {
        // Nothing matched: not replying is always possible, whatever the allowed actions say (WhatsAppAssistantAgent.NoCase), and the
        // second draft answers while Límites allows drafting (CO4-B).
        if (source == "fallback" && caseId is null)
            return !draftsWithoutCase ? (WhatsAppAssistantCaseSource.Fallback, null, null, WhatsAppAssistantAgent.NoCase)
                : agent.Limits.AllowedActions.Contains(WhatsAppAssistantActionKind.DraftedReply)
                    ? (WhatsAppAssistantCaseSource.Fallback, null, null, new(WhatsAppAssistantActionKind.DraftedReply)) : null;
        var found = source == "own" ? agent.Cases.SingleOrDefault(item => item.Id == caseId && item.IsActive) : null;
        return found is null || !agent.Limits.AllowedActions.Contains(found.Action.Kind) ? null
            : (WhatsAppAssistantCaseSource.Own, found.Id, found.When, found.Action);
    }

    private static string Fingerprint(Guid requestId, Guid proposalId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestId.ToString("N") + proposalId.ToString("N"))));
}
