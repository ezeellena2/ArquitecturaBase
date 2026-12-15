using System.Security.Cryptography;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFormDispatchPolicy(IWhatsAppFormRecipientReader recipients, IStructuredFormSource forms,
    IWhatsAppFlowEnvironment environment, IPermissionService permissions, IPhoneNumberParser phoneNumbers,
    IWhatsAppFlowProtector projections, IUserReader users, TimeProvider clock)
{
    public async Task<Result<WhatsAppFlowMessageResponse>> PrepareAsync(WhatsAppFormDispatchRow row,
        WhatsAppFlowSessionPayload payload, WhatsAppFlowAssistantContent? content, WhatsAppFlowSharedValues? shared, CancellationToken ct)
    {
        if (row.ExpiresAtUtc <= clock.GetUtcNow().UtcDateTime) return FlowErrors.StateConflict;
        var actor = row.OperatorUserId ?? row.UserId;
        if (row.OperatorUserId is {} sender && (await users.FindByIdAsync(sender,ct) is not { IsActive:true }
            || !await permissions.HasPermissionAsync(sender,WhatsAppPermissions.Read,ct)
            || !await permissions.HasPermissionAsync(sender,WhatsAppPermissions.Send,ct))) return WhatsAppChatErrors.SendPending;
        if (row.OperatorUserId is null && row.Origin != WhatsAppMessageOrigin.Assistant) return FlowErrors.StateConflict;
        var recipient = await recipients.FindAsync(row.ContactId,ct);
        if (recipient?.UserId != row.UserId || !recipient.IsActive
            || WhatsAppFormRecipientRevision.Create(actor,recipient) != payload.RecipientRevision) return FlowErrors.RecipientContextChanged;
        if (await forms.FindAcceptedSessionAsync(row.UserId,row.Culture,row.DefinitionId,row.VersionId,ct) is not { SendsChannelForm: true }) return FlowErrors.FormUnavailable;
        var initial = InitialValues(row,payload,content,shared);
        if (initial.IsFailure) return initial.Error;
        // r14 (task 9b): the marks and the notice the server sealed, as data of the first screen; nothing for another Flow.
        var marks = initial.Value.Marks;
        // The template catalog verifies phone membership before querying the account's templates.
        var account = row.IsTemplate ? environment.ConfiguredAccount() : await environment.VerifyAccountAsync(ct);
        if (account.IsFailure) return account.Error;
        if (!account.Value.HasSameIdentity(payload.Account)) return FlowErrors.AccountMismatch;
        var phone = WhatsAppIds.Parse(phoneNumbers,row.WaId);
        return phone.IsFailure ? WhatsAppChatErrors.DestinationMissing :
            new WhatsAppFlowMessageResponse(phone.Value,row.Body!,payload.ButtonText,payload.MetaFlowId,payload.Token,payload.StartScreen,account.Value,payload.Catalogs,
                marks.Objects.Count == 0 ? initial.Value.Values : initial.Value.Values.Concat(marks.Objects).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal))
                { Footer = row.Footer, Texts = marks.Texts, Flags = marks.Flags };
    }

    private Result<(IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>> Values, WhatsAppFlowDynamicData Marks)> InitialValues(WhatsAppFormDispatchRow row,
        WhatsAppFlowSessionPayload payload,WhatsAppFlowAssistantContent? content,WhatsAppFlowSharedValues? shared)
    {
        if(row.ProtectedProjection is null)
            return content is null && shared is null
                ? Result.Success<(IReadOnlyDictionary<string,IReadOnlyDictionary<string,string>>, WhatsAppFlowDynamicData)>((new Dictionary<string,IReadOnlyDictionary<string,string>>(), WhatsAppFlowDynamicData.Empty))
                : FlowErrors.StateConflict;
        WhatsAppFlowProjection projection;
        try { projection=projections.ReadProjection(row.BindingOperationId,row.BindingId,row.VersionId,row.Culture,row.ProtectedProjection); }
        catch(Exception exception) when(exception is CryptographicException or InvalidOperationException) { return FlowErrors.StateConflict; }
        if(projection.Hash != payload.ExpectedHash || projection.Culture != row.Culture) return FlowErrors.StateConflict;
        var values=new Dictionary<string,string>(StringComparer.Ordinal);
        if(content is not null)
        {
            var origin=content.Origin;
            if(origin.ProposedValues.Select(field=>field.FieldId).Distinct().Count()!=origin.ProposedValues.Count
                || origin.IncludedFieldIds.Distinct().Count()!=origin.IncludedFieldIds.Count) return FlowErrors.StateConflict;
            foreach(var fieldId in origin.IncludedFieldIds)
            {
                var proposed=origin.ProposedValues.SingleOrDefault(field=>field.FieldId==fieldId);
                var mapped=projection.Mapping.SingleOrDefault(field=>field.FieldId==fieldId);
                if(proposed is null || mapped is null || mapped.Type!=proposed.Type || mapped.Files is not null) return FlowErrors.StateConflict;
                values.Add(mapped.Key,proposed.Value);
            }
        }
        // Task 9c: a new send after a fixed validation opens with what the person sent, over what was proposed.
        foreach(var answer in content?.Answers ?? [])
        {
            if(projection.Mapping.SingleOrDefault(field=>field.FieldId==answer.FieldId) is not { Files: null } mapped || mapped.Type!=answer.Type) return FlowErrors.StateConflict;
            values[mapped.Key]=answer.Value;
        }
        // W3: what the person shared goes over the prefill, each value in its question; the prefill policy checks it like any other.
        foreach(var value in shared?.Values ?? [])
        {
            if(projection.Mapping.SingleOrDefault(field=>field.FieldId==value.FieldId) is not { Files: null } mapped) return FlowErrors.StateConflict;
            values[mapped.Key]=value.Value;
        }
        var prefill = WhatsAppFlowPrefillPolicy.Build(projection,values);
        if(prefill.IsFailure) return prefill.Error;
        return (prefill.Value, WhatsAppFlowMarks.Build(projection, content?.Server));
    }
}
