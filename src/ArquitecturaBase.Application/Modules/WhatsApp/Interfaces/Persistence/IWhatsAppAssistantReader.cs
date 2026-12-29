using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;

public sealed record WhatsAppSupportPhotoRow(Guid MessageId, string StorageKey, long Size, string Sha256)
{
    public override string ToString() => "WhatsAppSupportPhotoRow { Content = [REDACTED] }";
}

public interface IWhatsAppAssistantReader
{
    Task<WhatsAppAssistantSuggestionPointerResponse?> FindCurrentAsync(Guid contactId, CancellationToken ct);
    Task<WhatsAppOutgoingMessageRow?> FindOutgoingAsync(Guid contactId, Guid requestId, CancellationToken ct);
    Task<WhatsAppAssistantReferenceRow?> FindByOutgoingAsync(Guid outgoingId, CancellationToken ct);
    Task<WhatsAppAssistantReferenceRow?> FindAsync(Guid contactId, Guid requestId, CancellationToken ct);
    Task<WhatsAppAssistantSourceRow?> FindSourceAsync(Guid contactId, Guid sourceMessageId, CancellationToken ct);
    Task<WhatsAppAssistantChoiceRow?> FindLatestChoiceAsync(Guid contactId, CancellationToken ct);
    /// <summary>
    /// The oldest unanswered tap on an authoring summary's button (IA3-A) still to attend, by <c>InboundSequence</c>: the newest
    /// business inbound, or one that asks to create or to review an import and that a later message left behind less than a day
    /// ago (AB-350).
    /// </summary>
    Task<WhatsAppAssistantChoiceRow?> FindPendingAuthoringTapAsync(Guid contactId, CancellationToken ct);
    /// <summary>Casos del asistente: the newest business inbound when it is an unanswered tap on a button of a case's question.</summary>
    Task<WhatsAppAssistantChoiceRow?> FindLatestCaseTapAsync(Guid contactId, CancellationToken ct);
    /// <summary>The operation of the latest authoring summary sent to the contact: only its buttons count.</summary>
    Task<Guid?> FindLatestAuthoringRequestAsync(Guid contactId, CancellationToken ct);
    /// <summary>
    /// Fase 7: the oldest unanswered tap on a support button still to attend: the newest business inbound, or a «Crear pedido» that
    /// a later message left behind less than a day ago (AB-350).
    /// </summary>
    Task<WhatsAppAssistantChoiceRow?> FindPendingSupportTapAsync(Guid contactId, CancellationToken ct) =>
        Task.FromResult<WhatsAppAssistantChoiceRow?>(null);
    /// <summary>
    /// AB-338, rule 4: the oldest unanswered tap on a button of a load's summary («Confirmar», «Cambiar algo» or «Cancelar»), by
    /// <c>InboundSequence</c>: the newest business inbound, or one that a later message left behind less than a day ago. A creation tap
    /// of authoring or support still waiting goes first, and the other way around.
    /// </summary>
    Task<WhatsAppAssistantChoiceRow?> FindPendingConversationalLoadTapAsync(Guid contactId, CancellationToken ct) =>
        Task.FromResult<WhatsAppAssistantChoiceRow?>(null);
    /// <summary>Fase 7: the operation of the latest proposed support request sent to the contact: only its buttons count.</summary>
    Task<Guid?> FindLatestSupportRequestAsync(Guid contactId, CancellationToken ct) =>
        Task.FromResult<Guid?>(null);
    /// <summary>Fase 7: the stored JPEG/PNG photos of the support request's message and its paired messages across the operation chain.</summary>
    Task<IReadOnlyList<WhatsAppSupportPhotoRow>> ListSupportPhotosAsync(
        Guid contactId,
        Guid requestId,
        Guid sourceMessageId,
        Guid? previousRequestId,
        CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<WhatsAppSupportPhotoRow>>([]);
    /// <summary>The operation the next message changes, when the latest automatic reference is the reply to «Cambiar algo».</summary>
    Task<Guid?> FindChangeRequestAsync(Guid contactId, CancellationToken ct);
    /// <summary>Task 9 of the documents: the read document of a message, with its copy and its reading, whatever pairs with it now.</summary>
    Task<WhatsAppAssistantDocumentRow?> FindDocumentAsync(Guid contactId, Guid messageId, CancellationToken ct) =>
        Task.FromResult<WhatsAppAssistantDocumentRow?>(null);
    /// <summary>Task 9: the newest business inbound when it is an unanswered tap on an option of a document question.</summary>
    Task<WhatsAppAssistantChoiceRow?> FindLatestDocumentTapAsync(Guid contactId, CancellationToken ct) =>
        Task.FromResult<WhatsAppAssistantChoiceRow?>(null);
    /// <summary>The tap named by the inbox decision, even if already processed without an answer.</summary>
    Task<WhatsAppAssistantChoiceRow?> FindDocumentTapAsync(Guid contactId, Guid tapId, CancellationToken ct) =>
        Task.FromResult<WhatsAppAssistantChoiceRow?>(null);
    /// <summary>Task 9: the operation of the latest document question sent to the contact: only its options count.</summary>
    Task<Guid?> FindLatestDocumentRequestAsync(Guid contactId, CancellationToken ct) => Task.FromResult<Guid?>(null);
    /// <summary>
    /// Review of task 9: whether a tap on a document question may still change something, read before the inbox is asked and again under
    /// the contact's lock: the conversation and the question, and whether another tap on it got its own reference.
    /// </summary>
    Task<WhatsAppAssistantDocumentTapState> FindDocumentTapStateAsync(WhatsAppAssistantReferenceRow question, Guid tapId, DateTime nowUtc, CancellationToken ct) =>
        Task.FromResult(WhatsAppAssistantDocumentTapState.Open);
    /// <summary>
    /// VC1-A (task 29): whether the spreadsheet of a message was already answered in the person's conversation, because a first reference that
    /// carries it has its outgoing (the notice of its loads, or another answer). Read before answering a registration again and under the lock.
    /// A reference that continues a question (a form chosen from its list) counts only the references that continue that same question: the
    /// question itself answered the spreadsheet.
    /// </summary>
    Task<bool> ExistsAttachmentAnswerAsync(Guid contactId, Guid attachmentMessageId, CancellationToken ct, Guid? continuing = null) => Task.FromResult(false);
    Task<WhatsAppAssistantSourceRow?> FindLatestSourceAsync(Guid contactId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// ADR 0039: the contact of an engine operation of the channel, by its request: an interpretation's reference, an audio's
    /// normalization or a document's reading. Null if none is of this channel.
    /// </summary>
    Task<Guid?> FindOperationContactAsync(Guid requestId, CancellationToken ct);

    /// <summary>
    /// ADR 0039: when the latest source of the contact arrived, if it still waits for its turn (a burst of the agent, or a text whose
    /// spreadsheet is still downloading), with the predicate of the scan; null if none waits. Only observes: it reserves nothing.
    /// </summary>
    Task<DateTime?> FindWaitingSourceAsync(Guid contactId, CancellationToken ct);
    Task<int> CountOffersAsync(Guid contactId, DateTime fromUtc, DateTime toUtc, CancellationToken ct, Guid? excludingRequestId = null);
    Task<bool> ExistsCurrentContextAsync(WhatsAppAssistantReferenceRow reference, DateTime nowUtc, CancellationToken ct);

    /// <summary>
    /// Whether the reference's chat is still in Assistant, with its number and linked to its Subject at the reference's link
    /// revision. An effect outside the channel that a tap asks for («Crear» lets its owner create a draft) checks it first, as a
    /// case's buttons do, and the transaction checks it again (H20).
    /// </summary>
    Task<bool> ExistsCurrentLinkAsync(WhatsAppAssistantReferenceRow reference, CancellationToken ct);
    Task<bool> ExistsUnresolvedOfferAsync(Guid contactId, Guid excludingRequestId, CancellationToken ct);
    Task<bool> ExistsDeclinedAsync(Guid contactId, Guid definitionId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> ListDeclinedDefinitionIdsAsync(Guid subjectUserId, IReadOnlyCollection<Guid> definitionIds, CancellationToken ct);
    Task<IReadOnlyList<StructuredFormOfferReference>> ListOffersAsync(Guid subjectUserId, CancellationToken ct);
}
