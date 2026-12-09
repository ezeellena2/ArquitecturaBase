using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFormSendPolicy(
    IWhatsAppFormRecipientReader recipients, IStructuredFormSource forms, IWhatsAppFlowSessionReader bindings,
    IWhatsAppFlowProtector flowProtector, IWhatsAppFlowEnvironment environment,
    IPermissionService permissions, IPhoneNumberParser phoneNumbers, TimeProvider timeProvider)
{
    public async Task<Result<WhatsAppFormSendContext>> ResolveAsync(SendWhatsAppFormRequest request, Guid actor,
        CancellationToken cancellationToken)
    {
        var recipient = await recipients.FindAsync(request.ContactId, cancellationToken);
        if (recipient is null) return WhatsAppChatErrors.NotFound;
        if (recipient.UserId is not { } userId || !recipient.IsActive || recipient.Culture is not ("es" or "en"))
            return FlowErrors.RecipientContextChanged;
        var recipientRevision = WhatsAppFormRecipientRevision.Create(actor, recipient);
        if (!string.Equals(recipientRevision, request.ExpectedRecipientContextRevision, StringComparison.Ordinal))
            return FlowErrors.RecipientContextChanged;
        if (!await HasSenderPermissionsAsync(actor, cancellationToken)) return WhatsAppChatErrors.NotFound;
        var form = await forms.FindAsync(userId, recipient.Culture, request.DefinitionId, request.VersionId, cancellationToken);
        if (form is null) return FlowErrors.FormUnavailable;
        var prepared = await forms.PrepareAsync(userId, recipient.Culture, request.DefinitionId, request.VersionId, false, cancellationToken);
        if (!prepared.CanSend) return FlowErrors.CatalogPreparationBlocked;
        if (prepared.Culture is not ("es" or "en") || !form.SubmitLabel.ContainsKey(prepared.Culture)) return FlowErrors.FormUnavailable;
        return await ResolveBindingAsync(recipient, recipientRevision, form, prepared.Culture, cancellationToken);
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
        return await ResolveBindingAsync(recipient, WhatsAppFormRecipientRevision.Create(actor ?? userId, recipient),
            prefill.Form, prefill.Culture, ct);
    }

    private async Task<Result<WhatsAppFormSendContext>> ResolveBindingAsync(WhatsAppFormRecipientRow recipient,
        string recipientRevision, StructuredFormSelectionRow form, string culture, CancellationToken cancellationToken)
    {
        var buttonText = FlowTexts.Get("OpenForm", culture);
        var binding = await bindings.FindBindingAsync(form.DefinitionId, form.VersionId, culture, cancellationToken);
        if (binding is null) return FlowErrors.FormUnavailable;
        var projection = flowProtector.ReadProjection(binding.OperationId, binding.BindingId, binding.VersionId,
            binding.Culture, binding.ProtectedProjection);
        var startScreen = WhatsAppFlowStartScreen.Of(projection);
        if (startScreen is null) return FlowErrors.FormUnavailable;
        // H33: the request and the proposal compare the manifest with the configured account without asking Meta; the dispatch
        // worker is the one that verifies the number with Meta before sending.
        var account = environment.ConfiguredAccount();
        if (account.IsFailure) return account.Error;
        var manifest = flowProtector.ReadManifest(binding.OperationId, binding.NeutralOperationId,
            binding.VersionId, binding.ProtectedManifest);
        if (!account.Value.HasSameIdentity(manifest.Account)) return FlowErrors.AccountMismatch;
        return new WhatsAppFormSendContext(recipient, recipientRevision, form, binding, projection, buttonText, startScreen,
            account.Value, await environment.FindSessionLifetimeAsync(cancellationToken));
    }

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
        var binding = await bindings.FindBindingAsync(request.DefinitionId, request.VersionId, context.Binding.Culture, cancellationToken);
        return binding?.BindingId == context.Binding.BindingId ? recipient : FlowErrors.FormUnavailable;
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
        var binding = await bindings.FindBindingAsync(context.Form.DefinitionId, context.Form.VersionId, context.Binding.Culture, ct);
        return binding?.BindingId == context.Binding.BindingId ? recipient : FlowErrors.FormUnavailable;
    }

    public Task<ArquitecturaBase.Application.Models.StructuredData.StructuredFormPreparationResponse> PrepareAsync(
        WhatsAppFormSendContext context, CancellationToken ct) => forms.PrepareAsync(context.Recipient.UserId!.Value,
            context.Recipient.Culture!, context.Form.DefinitionId, context.Form.VersionId, true, ct);

    public Result<ArquitecturaBase.Domain.ValueObjects.PhoneNumber> ValidateContact(WhatsAppContact contact)
    {
        if (!WhatsAppChatService.IsReplyWindowOpen(contact, timeProvider.GetUtcNow().UtcDateTime))
            return WhatsAppChatErrors.WindowClosed;
        return WhatsAppIds.Parse(phoneNumbers, contact.WaId);
    }

    private async Task<bool> HasSenderPermissionsAsync(Guid actor, CancellationToken cancellationToken) =>
        await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Read, cancellationToken)
        && await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Send, cancellationToken);
}
