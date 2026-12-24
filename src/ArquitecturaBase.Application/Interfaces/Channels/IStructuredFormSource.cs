using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

public interface IStructuredFormSource
{
    Task<Result<StructuredFormSuggestionsResponse>> ListSuggestionsAsync(Guid recipientUserId, string recipientCulture, Guid sourceRecordId, CancellationToken cancellationToken);
    Task<Result<StructuredFormSuggestionPreparationResponse>> PrepareSuggestionAsync(StructuredFormSuggestionPreparationRequest request, CancellationToken cancellationToken);
    Task<Result<StructuredFormClarificationResponse>> ValidateClarificationAsync(StructuredFormClarificationRequest request, CancellationToken cancellationToken);
    Task<Result<StructuredFormPrefillResponse>> ValidatePrefillAsync(StructuredFormPrefillRequest request, CancellationToken cancellationToken);
    Task<StructuredFormPreparationResponse> PrepareAsync(Guid recipientUserId, string recipientCulture,
        Guid definitionId, Guid versionId, bool forSending, CancellationToken cancellationToken);
    /// <summary>Serializes selecting this definition with changes to its lifecycle in the caller's transaction.</summary>
    Task LockSelectionAsync(Guid definitionId, CancellationToken cancellationToken);
    Task<StructuredFormSelectionRow?> FindAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken);
    Task<StructuredFormSelectionRow?> FindAcceptedSessionAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken cancellationToken);
    /// <summary>The published forms the assistant can send, for the configuration of its cases; not tied to a recipient.</summary>
    Task<IReadOnlyList<StructuredAssistantFormRow>> ListAssistantFormsAsync(string culture, CancellationToken cancellationToken);
    /// <summary>The forms the assistant can offer to this account now, named with their emoji as the person reads them; none without permission.</summary>
    Task<IReadOnlyList<StructuredAssistantFormRow>> ListOfferableFormsAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken);
    Task<bool> HasEligibleAsync(Guid recipientUserId, string recipientCulture, CancellationToken cancellationToken);
    Task<PagedResult<StructuredFormSelectionRow>> ListAsync(Guid recipientUserId, string recipientCulture,
        ListStructuredFormsRequest request, CancellationToken cancellationToken);
}
