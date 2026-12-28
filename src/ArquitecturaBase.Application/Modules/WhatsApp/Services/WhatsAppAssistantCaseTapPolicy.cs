using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantCaseTapPolicy(IWhatsAppAssistantAgentReader agents, IWhatsAppConversationRepository conversations,
    IWhatsAppAssistantRepository requests, IWhatsAppMessageRepository messages, WhatsAppAssistantHandoffPolicy handoffs,
    WhatsAppAssistantReplyPolicy replies, TimeProvider clock)
{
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
        var question = await FindQuestionAsync(contact, tap, ct);
        if (question is null)
        {
            message.MarkAssistantProcessed(nowUtc);
            return true;
        }

        var context = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(question.Original));
        var button = CurrentButton(question, context.Culture);
        if (button?.Destination == WhatsAppAssistantButtonDestination.SendForm) return false;

        message.MarkAssistantProcessed(nowUtc);
        var text = button?.Destination == WhatsAppAssistantButtonDestination.ExactText
            ? button.Text?.For(context.Culture, question.Agent.OriginalCulture) : null;
        string? code = text is null ? "button" : null;
        if (text is not null && !await replies.FitsDayAsync(contact.Id, context.TimeZoneId, 1, question.Agent, ct))
            (text, code) = (null, "dailyReplyLimit");

        var original = question.Original;
        var row = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, tap.Id, original.ActorUserId!.Value,
            original.SubjectUserId, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
            original.ContextJson!, nowUtc, nowUtc.AddDays(1));
        requests.Add(row);
        return await AnswerAsync(contact, row, question, context.Culture, text, code, nowUtc, ct);
    }

    private async Task<Question?> FindQuestionAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap, CancellationToken ct)
    {
        var original = WhatsAppAssistantCaseButtonCodec.TryParse(tap.ReplyId, out var requestId, out var index)
            ? await requests.GetByRequestAsync(requestId, ct) : null;
        var outgoing = original?.OutgoingId is { } outgoingId ? await conversations.GetOutgoingAsync(outgoingId, ct) : null;
        var sent = outgoing?.QuickReplies.SingleOrDefault(reply => reply.Id == tap.ReplyId);
        var record = WhatsAppAssistantReplyRecordCodec.Parse(outgoing?.AssistantReplyJson);
        var agent = await agents.FindMainAsync(ct);
        // A tap that is not on a question of the agent, or that comes when the conversation is not the assistant's, is only marked.
        if (original is not { Kind: WhatsAppAssistantRequestKind.Automatic, ActorUserId: { }, ContextJson: { }, ProposalId: { } }
            || original.ContactId != contact.Id || outgoing?.Origin != WhatsAppMessageOrigin.Assistant || sent is null
            || record is not { Kind: WhatsAppAssistantActionKind.AskButtons, CaseId: { } caseId } || agent is null
            || contact.Mode != WhatsAppConversationMode.Assistant || contact.UserId != original.SubjectUserId || contact.LinkRevision != original.LinkRevision
            || contact.WaId is null || await requests.GetBySourceAsync(contact.Id, tap.Id, WhatsAppAssistantRequestKind.Automatic, ct) is not null)
            return null;

        return new(original, agent, caseId, record.CaseTitle, index, sent.Title);
    }

    private static WhatsAppAssistantButton? CurrentButton(Question question, string culture)
    {
        var button = question.Agent.Cases.SingleOrDefault(item => item.Id == question.CaseId && item.IsActive)
            ?.Action.Buttons?.ElementAtOrDefault(question.Index);
        // What the button does now must still match what the person saw.
        return button is not null && button.Title.For(culture, question.Agent.OriginalCulture) == question.Title ? button : null;
    }

    private async Task<bool> AnswerAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, Question question,
        string culture, string? text, string? code, DateTime nowUtc, CancellationToken ct)
    {
        var agent = question.Agent;
        if (text is null && !WhatsAppAssistantHandoffPolicy.Allowed(agent))
            return (await replies.ApplyAsync(contact, row, WhatsAppAssistantUnsentReplyPolicy.FixedText(row.RequestId, culture, code!,
                new(WhatsAppAssistantCaseSource.Own, question.CaseId, question.CaseTitle)), ct)).IsSuccess;
        var reason = code == "button" ? question.Title : null;
        var why = WhatsAppAssistantReplyRecordCodec.Serialize(new(text is null ? WhatsAppAssistantActionKind.Handoff : WhatsAppAssistantActionKind.ExactText,
            WhatsAppAssistantCaseSource.Own, question.CaseId, question.CaseTitle, "", [], 1, 1, code, reason, question.Title));
        var reply = text is not null
            ? WhatsAppOutgoingMessage.CreateAssistantText(row.SubjectUserId, contact.Id, row.RequestId, text, nowUtc, contact.LinkRevision, contact.WaId!, row.ModeRevision)
            : await handoffs.HandOffAsync(contact, row.SubjectUserId, row.RequestId, code!, reason,
                agent.Profile.HandoffMessage.For(culture, agent.OriginalCulture), ct);
        if (reply is null)
        {
            if (!row.RecordOutcome(why) || !row.FinishWithoutReply(false, nowUtc)) throw new InvalidOperationException("A tap could not record its outcome.");
            return true;
        }

        if (text is not null) conversations.Add(reply);
        reply.ExplainAssistantReply(why);
        var proposalId = question.Original.ProposalId!.Value;
        if (!row.Ready(proposalId, null, nowUtc) || !row.Accept(reply.Id, WhatsAppAssistantReplyPolicy.Fingerprint(row.RequestId, proposalId), null, nowUtc))
            throw new InvalidOperationException("A tap could not be answered.");
        return true;
    }

    private sealed record Question(WhatsAppAssistantRequest Original, WhatsAppAssistantAgentRow Agent, Guid CaseId,
        string? CaseTitle, int Index, string Title);
}
