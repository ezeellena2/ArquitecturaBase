using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantChoicePolicy(IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantAutomaticPolicy automatic,
    IWhatsAppConversationRepository conversations, TimeProvider clock)
{
    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow choice,
        CancellationToken ct)
    {
        var requestId = WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var parsedRequest, out _, out _) ? parsedRequest : Guid.Empty;
        var question = requestId == Guid.Empty ? null : await requests.GetByRequestAsync(requestId, ct);
        if (question?.ContactId == contact.Id && question.Kind == WhatsAppAssistantRequestKind.Automatic
            && question.State == WhatsAppAssistantRequestState.Ready && question.QuestionOutgoingId.HasValue && question.DefinitionId is null
            && await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(question), ct) is null
            && await reader.FindSourceAsync(contact.Id, question.SourceMessageId, ct) is { } original)
            return Result.Success<WhatsAppAssistantWorkResponse?>(WhatsAppAssistantWaitingTurnPolicy.Work(question, original, false));
        await automatic.MarkChoiceAsync(choice, contact.Id, ct);
        return Result.Success<WhatsAppAssistantWorkResponse?>(null);
    }

    public async Task<(WhatsAppAssistantChoiceRow? Choice, Guid? Definition, Guid? Version)> ReadAsync(
        Guid contactId, Guid requestId, WhatsAppAssistantReferenceRow original, CancellationToken ct)
    {
        var choice = original.State == WhatsAppAssistantRequestState.Ready && original.QuestionOutgoingId.HasValue
            ? await reader.FindLatestChoiceAsync(contactId, ct) : null;
        return choice is not null && WhatsAppAssistantReplyCodec.TryParse(choice.ReplyId, out var chosenRequest, out var definition, out var version)
            && chosenRequest == requestId ? (choice, definition, version) : (choice, null, null);
    }

    // An intervening message leaves the earlier tap unmarked and the question open.
    public async Task<bool> CanApplyAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppAssistantChoiceRow? choice,
        Result<WhatsAppAssistantSuggestionView> observed, CancellationToken ct)
    {
        var currentChoice = await reader.FindLatestChoiceAsync(contact.Id, ct);
        if (choice is null || currentChoice?.Id != choice.Id || currentChoice.ReplyId != choice.ReplyId) return false;
        await automatic.MarkChoiceAsync(choice, contact.Id, ct);
        var question = row.QuestionOutgoingId is { } questionId ? await conversations.GetOutgoingAsync(questionId, ct) : null;
        if (question?.ContactId != contact.Id || question.Origin != WhatsAppMessageOrigin.Assistant
            || question.Kind != WhatsAppOutgoingMessageKind.QuickReplies || !question.QuickReplies.Any(reply => reply.Id == choice.ReplyId))
            return false;
        if (await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), ct) is not null
            || observed.IsFailure || observed.Value.Prefill is null)
        {
            row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
            return false;
        }
        return true;
    }
}
