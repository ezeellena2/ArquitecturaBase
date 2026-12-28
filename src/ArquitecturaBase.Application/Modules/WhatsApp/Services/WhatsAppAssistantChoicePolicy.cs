using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantChoicePolicy(IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantAutomaticPolicy automatic)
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
}
