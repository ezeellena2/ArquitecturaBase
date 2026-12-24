using System.Globalization;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

internal sealed class BusinessFormSource(IFormSelectionReader reader, IPermissionService permissions, IFormDraftRepository drafts, FormCatalogPreparationPolicy preparation, FormAssistantPrefillPolicy prefill, FormAssistantClarificationPolicy clarification, FormSuggestionRuntimePolicy suggestions, FormAssistantCandidatePolicy candidates, FormConversationGuard? conversationGuard = null) : IStructuredFormSource
{
    public Task<Result<StructuredFormSuggestionsResponse>> ListSuggestionsAsync(Guid recipientUserId, string recipientCulture, Guid sourceRecordId, CancellationToken cancellationToken) =>
        suggestions.ListAsync(recipientUserId, recipientCulture, sourceRecordId, cancellationToken);
    public Task<Result<StructuredFormSuggestionPreparationResponse>> PrepareSuggestionAsync(StructuredFormSuggestionPreparationRequest request, CancellationToken cancellationToken) =>
        suggestions.PrepareAsync(request, cancellationToken);
    public Task<Result<StructuredFormClarificationResponse>> ValidateClarificationAsync(StructuredFormClarificationRequest request, CancellationToken cancellationToken) =>
        clarification.ValidateAsync(request, cancellationToken);
    public Task<Result<StructuredFormPrefillResponse>> ValidatePrefillAsync(StructuredFormPrefillRequest request, CancellationToken cancellationToken) =>
        prefill.ValidateAsync(request, cancellationToken);
    public async Task<StructuredFormPreparationResponse> PrepareAsync(Guid recipientUserId, string recipientCulture,
        Guid definitionId, Guid versionId, bool forSending, CancellationToken cancellationToken)
    {
        if (await FindAsync(recipientUserId, recipientCulture, definitionId, versionId, cancellationToken) is null)
            return new([], [new(Guid.Empty, "", FormRecordErrors.AuthorizationChanged.Code)]);
        return await preparation.PrepareAsync(recipientUserId, recipientCulture, definitionId, versionId, forSending, cancellationToken);
    }
    public Task LockSelectionAsync(Guid definitionId, CancellationToken cancellationToken) => drafts.LockDefinitionAsync(definitionId, cancellationToken);
    public async Task<StructuredFormSelectionRow?> FindAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (recipientUserId == Guid.Empty || recipientCulture is not ("es" or "en")
            || !await permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)) return null;
        return await reader.FindAsync(definitionId, versionId, cancellationToken);
    }
    public async Task<StructuredFormSelectionRow?> FindAcceptedSessionAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (recipientUserId == Guid.Empty || recipientCulture is not ("es" or "en")
            || !await permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)) return null;
        var row = await reader.FindPublishedAsync(definitionId, versionId, cancellationToken);
        return row is null || !row.SendsChannelForm && (!row.Converses || !(conversationGuard?.Offered ?? true)) ? null : row;
    }
    public async Task<IReadOnlyList<StructuredAssistantFormRow>> ListAssistantFormsAsync(string culture, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (culture is not ("es" or "en")) return [];
        var rows = await reader.ListChannelFormsAsync(culture, cancellationToken);
        var offersConversation = conversationGuard?.Offered ?? true;
        var order = StringComparer.Create(CultureInfo.GetCultureInfo(culture), ignoreCase: true);
        return [.. rows.Where(row => row.SendsChannelForm || row.Converses && offersConversation)
            .Select(row => new StructuredAssistantFormRow(row.DefinitionId, Name(row.NameJson, row.Culture, culture),
                string.IsNullOrWhiteSpace(row.OfferWhen) ? null : row.OfferWhen.Trim()))
            .OrderBy(form => form.Name, order)];
    }

    public async Task<IReadOnlyList<StructuredAssistantFormRow>> ListOfferableFormsAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken)
    {
        // The same candidates the model reads: their permission, «when to offer» and options the account can choose.
        var prepared = await candidates.ListAsync(recipientUserId, recipientCulture, cancellationToken);
        if (prepared.IsFailure) return [];
        var order = StringComparer.Create(CultureInfo.GetCultureInfo(recipientCulture), ignoreCase: true);
        return [.. prepared.Value.Forms.Select(candidate => (candidate.Form,
                Name: FormAssistantCandidatePolicy.Text(candidate.Form.Name, recipientCulture, candidate.OriginalCulture), candidate.OfferWhen))
            .OrderBy(form => form.Name, order)
            .Select(form => new StructuredAssistantFormRow(form.Form.DefinitionId, StructuredFormTitle.With(form.Form.Icon, form.Name), form.OfferWhen))];
    }

    private static string Name(string json, string original, string culture)
    {
        var names = FormDraftPolicy.Read<Dictionary<string, string>>(json);
        return names.GetValueOrDefault(culture) is { Length: > 0 } name ? name : names.GetValueOrDefault(original) ?? "";
    }

    public async Task<bool> HasEligibleAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return recipientUserId != Guid.Empty && recipientCulture is "es" or "en"
            && await permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)
            && await reader.ExistsAsync(cancellationToken);
    }

    public async Task<PagedResult<StructuredFormSelectionRow>> ListAsync(Guid recipientUserId, string recipientCulture,
        ListStructuredFormsRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (recipientUserId == Guid.Empty || recipientCulture is not ("es" or "en")
            || !await permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken))
            return new([], request.Page, request.PageSize, 0);
        return await reader.ListAsync(recipientCulture, request, cancellationToken);
    }
}
