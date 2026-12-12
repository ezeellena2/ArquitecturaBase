using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFormSendPolicy(
    IWhatsAppFormRecipientReader recipients, IStructuredFormSource forms, WhatsAppFormBindingPolicy bindingPolicy,
    IWhatsAppChatTemplates templates,
    IPermissionService permissions, IPhoneNumberParser phoneNumbers, TimeProvider timeProvider)
{
    public Task<Result<WhatsAppFormSendContext>> ResolveAsync(SendWhatsAppFormRequest request, Guid actor,
        CancellationToken cancellationToken) => ResolveSelectionAsync(request.ContactId, request.DefinitionId,
            request.VersionId, actor, request.ExpectedRecipientContextRevision, cancellationToken);

    public async Task<Result<WhatsAppFormSendContext>> ResolveSelectionAsync(Guid contactId, Guid definitionId, Guid versionId,
        Guid actor, string? expectedRecipientRevision, CancellationToken cancellationToken)
    {
        var recipient = await recipients.FindAsync(contactId, cancellationToken);
        if (recipient is null) return WhatsAppChatErrors.NotFound;
        if (recipient.UserId is not { } userId || !recipient.IsActive || recipient.Culture is not ("es" or "en"))
            return FlowErrors.RecipientContextChanged;
        var recipientRevision = WhatsAppFormRecipientRevision.Create(actor, recipient);
        if (expectedRecipientRevision is not null && !string.Equals(recipientRevision, expectedRecipientRevision, StringComparison.Ordinal))
            return FlowErrors.RecipientContextChanged;
        if (!await HasSenderPermissionsAsync(actor, cancellationToken)) return WhatsAppChatErrors.NotFound;
        var form = await forms.FindAsync(userId, recipient.Culture, definitionId, versionId, cancellationToken);
        if (form is null) return FlowErrors.FormUnavailable;
        var prepared = await forms.PrepareAsync(userId, recipient.Culture, definitionId, versionId, false, cancellationToken);
        if (!prepared.CanSend) return FlowErrors.CatalogPreparationBlocked;
        if (prepared.Culture is not ("es" or "en") || !form.SubmitLabel.ContainsKey(prepared.Culture)) return FlowErrors.FormUnavailable;
        return await bindingPolicy.ResolveAsync(recipient, recipientRevision, form, prepared.Culture, cancellationToken);
    }

    public async Task<Result<WhatsAppFormSendContext>> ResolveProposedAsync(Guid contactId, StructuredFormPrefillResponse prefill,
        Guid? actor, CancellationToken ct)
    {
        var recipient = await recipients.FindAsync(contactId, ct);
        if (recipient is null) return WhatsAppChatErrors.NotFound;
        if (recipient.UserId is not {} userId || !recipient.IsActive || recipient.Culture is not ("es" or "en")
            || prefill.Culture is not ("es" or "en")) return FlowErrors.RecipientContextChanged;
        if (actor is {} sender && !await HasSenderPermissionsAsync(sender, ct)) return WhatsAppAssistantErrors.Forbidden;
        if (!prefill.Form.SubmitLabel.ContainsKey(prefill.Culture)) return FlowErrors.FormUnavailable;
        return await bindingPolicy.ResolveAsync(recipient, WhatsAppFormRecipientRevision.Create(actor ?? userId, recipient),
            prefill.Form, prefill.Culture, ct);
    }

    public Task<Result<WhatsAppApprovedChatTemplate>> FindApprovedTemplateAsync(WhatsAppFormSendContext context, CancellationToken ct) =>
        WhatsAppFlowLocationPolicy.Question(context.Projection) is not null
            ? Task.FromResult(Result.Failure<WhatsAppApprovedChatTemplate>(WhatsAppTemplateErrors.Unavailable))
            : templates.FindFlowAsync(context.Binding.MetaFlowId, context.Binding.Culture, context.StartScreen, ct);

    public async Task<Result<WhatsAppFormRecipientRow>> RevalidateAsync(WhatsAppFormSendContext context,
        SendWhatsAppFormRequest request, Guid actor, CancellationToken cancellationToken)
    {
        await forms.LockSelectionAsync(request.DefinitionId, cancellationToken);
        var recipient = await recipients.FindAsync(request.ContactId, cancellationToken);
        if (recipient is null || recipient.UserId != context.Recipient.UserId || !recipient.IsActive
            || WhatsAppFormRecipientRevision.Create(actor, recipient) != context.RecipientRevision
            || !await HasSenderPermissionsAsync(actor, cancellationToken))
            return FlowErrors.RecipientContextChanged;
        var form = await forms.FindAsync(recipient.UserId!.Value, recipient.Culture!, request.DefinitionId, request.VersionId, cancellationToken);
        if (form is null) return FlowErrors.FormUnavailable;
        return await bindingPolicy.IsCurrentAsync(context, cancellationToken) ? recipient : FlowErrors.FormUnavailable;
    }

    public async Task<Result<WhatsAppFormRecipientRow>> RevalidateProposedAsync(WhatsAppFormSendContext context, Guid? actor, CancellationToken ct)
    {
        await forms.LockSelectionAsync(context.Form.DefinitionId, ct);
        return await RevalidateLockedProposalAsync(context, actor, ct);
    }

    public async Task LockProposedDefinitionsAsync(IEnumerable<Guid> definitionIds, CancellationToken ct)
    {
        foreach (var definitionId in definitionIds.Distinct().Order())
            await forms.LockSelectionAsync(definitionId, ct);
    }

    /// <summary>Revalidates a send after the caller has locked the definition in its transaction.</summary>
    public async Task<Result<WhatsAppFormRecipientRow>> RevalidateLockedProposalAsync(WhatsAppFormSendContext context, Guid? actor, CancellationToken ct)
    {
        var recipient = await recipients.FindAsync(context.Recipient.ContactId, ct);
        if (recipient is null || recipient.UserId != context.Recipient.UserId || !recipient.IsActive
            || recipient.UserId is not {} userId || WhatsAppFormRecipientRevision.Create(actor ?? userId, recipient) != context.RecipientRevision
            || actor is {} sender && !await HasSenderPermissionsAsync(sender, ct)) return FlowErrors.RecipientContextChanged;
        if (await forms.FindAsync(userId, recipient.Culture!, context.Form.DefinitionId, context.Form.VersionId, ct) is null)
            return FlowErrors.FormUnavailable;
        return await bindingPolicy.IsCurrentAsync(context, ct) ? recipient : FlowErrors.FormUnavailable;
    }

    public Task<ArquitecturaBase.Application.Models.StructuredData.StructuredFormPreparationResponse> PrepareAsync(
        WhatsAppFormSendContext context, CancellationToken ct) => forms.PrepareAsync(context.Recipient.UserId!.Value,
            context.Recipient.Culture!, context.Form.DefinitionId, context.Form.VersionId, true, ct);

    public Result<ArquitecturaBase.Domain.ValueObjects.PhoneNumber> ValidateContact(WhatsAppContact contact, bool usingTemplate = false)
    {
        if (!usingTemplate && !WhatsAppChatService.IsReplyWindowOpen(contact, timeProvider.GetUtcNow().UtcDateTime))
            return WhatsAppChatErrors.WindowClosed;
        return WhatsAppIds.Parse(phoneNumbers, contact.WaId);
    }

    private async Task<bool> HasSenderPermissionsAsync(Guid actor, CancellationToken cancellationToken) =>
        await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Read, cancellationToken)
        && await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Send, cancellationToken);
}
