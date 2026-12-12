using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppFormBindingPolicy(IWhatsAppFlowSessionReader bindings, IWhatsAppFlowProtector protector,
    IWhatsAppFlowEnvironment environment)
{
    public async Task<Result<WhatsAppFormSendContext>> ResolveAsync(WhatsAppFormRecipientRow recipient,
        string recipientRevision, StructuredFormSelectionRow form, string culture, CancellationToken ct)
    {
        var binding = await bindings.FindBindingAsync(form.DefinitionId, form.VersionId, culture, ct);
        if (binding is null) return FlowErrors.FormUnavailable;
        var projection = protector.ReadProjection(binding.OperationId, binding.BindingId, binding.VersionId,
            binding.Culture, binding.ProtectedProjection);
        var startScreen = WhatsAppFlowStartScreen.Of(projection);
        if (startScreen is null) return FlowErrors.FormUnavailable;

        var account = environment.ConfiguredAccount();
        if (account.IsFailure) return account.Error;
        var manifest = protector.ReadManifest(binding.OperationId, binding.NeutralOperationId,
            binding.VersionId, binding.ProtectedManifest);
        if (!account.Value.HasSameIdentity(manifest.Account)) return FlowErrors.AccountMismatch;

        return new WhatsAppFormSendContext(recipient, recipientRevision, form, binding, projection,
            FlowTexts.Get("OpenForm", culture), startScreen, account.Value, await environment.FindSessionLifetimeAsync(ct));
    }

    public async Task<bool> IsCurrentAsync(WhatsAppFormSendContext context, CancellationToken ct)
    {
        var binding = await bindings.FindBindingAsync(context.Form.DefinitionId, context.Form.VersionId, context.Binding.Culture, ct);
        return binding?.BindingId == context.Binding.BindingId;
    }
}
