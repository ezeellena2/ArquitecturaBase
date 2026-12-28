using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantServerAnswerPolicy(
    WhatsAppAssistantAccessPolicy access, WhatsAppAssistantSuggestionPolicy proposals, IWhatsAppAssistantReader reader,
    IWhatsAppAssistantRepository requests, IWhatsAppConversationRepository conversations, WhatsAppAssistantAutomaticPolicy automatic,
    WhatsAppConversationalLoadApplyPolicy loads)
{
    public async Task<WhatsAppAssistantServerAnswer?> PrepareAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        var original=await reader.FindAsync(contactId,requestId,ct);
        if(original is null || original.State!=WhatsAppAssistantRequestState.Pending)return null;
        // AB-338, E4: a tap on an option of a load's missing question is decoded by the server, outside the unit of work.
        Result<WhatsAppConversationalLoadTurnPlan>? answer=null;
        WhatsAppConversationalLoadReplacedAnswer? replacedAnswer=null;
        Result<WhatsAppConversationalLoadTurnPlan>? filed=null;
        var loadPermissionRevoked = false;
        var tap=!original.IsAlways && proposals.LoadTurns is not null ? await reader.FindSourceAsync(contactId,original.SourceMessageId,ct) : null;
        if (!original.IsAlways && proposals.LoadTurns is not null && WhatsAppAssistantTurnOpeningPolicy.LoadsConversation(original)
            && !await proposals.LoadTurns.CanCreateAsync(original.SubjectUserId, ct))
        {
            loadPermissionRevoked = true;
        }
        else if(tap is not null && WhatsAppConversationalLoadOpeningPolicy.IsLoadAnswer(tap))
        {
            answer=await proposals.LoadTurns!.PrepareAnswerAsync(original,tap.ReplyId,tap.Body,ct);
            if (answer is { IsFailure: true } && answer.Error == WhatsAppAssistantErrors.StateConflict)
                replacedAnswer = await proposals.LoadTurns.PrepareReplacedAnswerAsync(original, tap.ReplyId, ct);
        }
        // AB-338, E5: a photo or a document that came alone and was not read is attached by the server, without the model.
        else if(tap is not null && WhatsAppConversationalLoadOpeningPolicy.IsLoadFile(tap) && WhatsAppAssistantTurnOpeningPolicy.LoadsConversation(original))
            filed=await proposals.LoadTurns!.PrepareFileAsync(original,tap.Document!,ct);
        else if(!original.IsAlways)return null;
        var view=!loadPermissionRevoked && answer is null && filed is null?await proposals.ReadConfiguredAsync(original,null,ct):null;
        Result<WhatsAppFormSendContext?>? prepared=null;
        if(original.Kind==WhatsAppAssistantRequestKind.Automatic && view is {IsSuccess:true})
            prepared=await automatic.ResolveAsync(contactId,view.Value,ct);
        return new(original, loadPermissionRevoked, answer, replacedAnswer, filed, view, prepared);
    }

    public async Task<Result> ApplyAsync(Guid contactId, Guid requestId, WhatsAppAssistantServerAnswer response, CancellationToken token)
    {
        var (original, loadPermissionRevoked, answer, replacedAnswer, filed, view, prepared) = response;
        if (loadPermissionRevoked) return await loads.CompleteLoadUnavailableAsync(contactId, original, token);
        if(answer is {} planned)return await loads.CompleteLoadAnswerAsync(contactId,original,planned,replacedAnswer,token);
        if(filed is {} attached)return await loads.ApplyLoadAsync(contactId,original.RequestId,attached,proposals.LoadTurns!,token);
        var configured=view!;
        var contact=await conversations.GetForUpdateAsync(contactId,token);
        var row=await requests.GetByRequestAsync(requestId,token);
        if(contact is null || row?.ContactId!=contactId || !row.IsAlways || row.State!=WhatsAppAssistantRequestState.Pending)return Result.Success();
        if(configured.IsFailure || configured.Value.Prefill is null || await access.RevalidateAsync(contact,WhatsAppAssistantSuggestionPolicy.Reference(row),token) is not null
            || !WhatsAppAssistantTurnOpeningPolicy.MatchesSource(row,await reader.FindLatestSourceAsync(contactId,token)))
        {
            row.FinishWithoutReply(true,proposals.NowUtc);return Result.Success();
        }
        if(row.Kind==WhatsAppAssistantRequestKind.Manual)
            return row.Ready(null,configured.Value.Prefill.Form.DefinitionId,proposals.NowUtc)?Result.Success():WhatsAppAssistantErrors.StateConflict;
        if(prepared is not {IsSuccess:true} context || (await automatic.AcceptAsync(contact,row,configured.Value,context.Value,token)).IsFailure)
            row.FinishWithoutReply(true,proposals.NowUtc);
        return Result.Success();
    }
}

internal sealed record WhatsAppAssistantServerAnswer(
    WhatsAppAssistantReferenceRow Original,
    bool LoadPermissionRevoked,
    Result<WhatsAppConversationalLoadTurnPlan>? Answer,
    WhatsAppConversationalLoadReplacedAnswer? ReplacedAnswer,
    Result<WhatsAppConversationalLoadTurnPlan>? Filed,
    Result<WhatsAppAssistantSuggestionView>? View,
    Result<WhatsAppFormSendContext?>? Prepared)
{
    public override string ToString() => "WhatsAppAssistantServerAnswer { Content = [REDACTED] }";
}
