using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

/// <summary>
/// Reads for the documents capabilities and the inbox «Documentos recibidos», without tracking: the forms a document can be read for,
/// the catalog options a reading fills, the repetitions of a document, the inbox with its filters, search and counts, a document with
/// its history, the origin of the responses passed from it and the copies of the live documents. Fixed queries, bounded in SQL.
/// </summary>
public interface IFormReceivedDocumentReader
{
    /// <summary>Active versions published in a channel whose sealed reading exists (the caller checks it is on), up to 101.</summary>
    Task<IReadOnlyList<FormDocumentFormRow>> ListReadingFormsAsync(CancellationToken cancellationToken);
    /// <summary>Whether some form published in a channel has its reading on (task 8), asked in SQL without reading any schema.</summary>
    Task<bool> ExistsReadingFormAsync(CancellationToken cancellationToken);
    /// <summary>The same forms with their reading on (filtered in the query), only by what names them, the first 100.</summary>
    Task<IReadOnlyList<FormDocumentFormNameRow>> ListReadingFormNamesAsync(CancellationToken cancellationToken);
    /// <summary>The active published version of a form, in a channel or only in the app, or null.</summary>
    Task<FormDocumentFormRow?> FindActiveFormAsync(Guid definitionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormDocumentCatalogNameRow>> ListCatalogNamesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken);
    /// <summary>
    /// The first active option of a catalog whose text (either language, ignoring case) or whose field (its id in "D" format) equals the
    /// value, or null; options by code are read with <see cref="IFormCatalogItemCodeReader"/>.
    /// </summary>
    Task<FormDocumentCatalogItemRow?> FindCatalogItemAsync(Guid catalogId, string field, string value, CancellationToken cancellationToken);
    /// <summary>The texts of the given options of a catalog, by id.</summary>
    Task<IReadOnlyList<FormDocumentCatalogItemRow>> ListCatalogItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken);
    /// <summary>
    /// Where the same file or the same data already are in a form: its current responses with a file of that SHA-256 or with all the
    /// given values, and the inbox documents of the form with that SHA-256 that were not discarded, the earliest first, at most two.
    /// Without a SHA-256 (a row of a spreadsheet, VC1-A) only the responses with all the given values.
    /// </summary>
    Task<IReadOnlyList<FormDocumentRepetitionRow>> ListRepetitionsAsync(Guid definitionId, string? sha256, IReadOnlyList<FormDocumentRepetitionKey> keys,
        Guid? exceptDocumentId, CancellationToken cancellationToken);
    Task<FormReceivedDocumentStoredRow?> FindAsync(Guid documentId, CancellationToken cancellationToken);
    /// <summary>The document of a channel source, never a row of a spreadsheet (VC1-A).</summary>
    Task<FormReceivedDocumentStoredRow?> FindBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken);
    /// <summary>The unsent file's decisions, or only the first protected choice for a specific document.</summary>
    Task<IReadOnlyList<FormReceivedDocumentDecisionRow>> ListProtectedDecisionsAsync(string channelId, string sourceId, Guid senderUserId,
        Guid? choiceDocumentId, CancellationToken cancellationToken);
    /// <summary>VC1-A: every entry of a channel source: the rows of its spreadsheet in the order of its book, or its single entry.</summary>
    Task<IReadOnlyList<FormReceivedDocumentStoredRow>> ListBySourceAsync(string channelId, string sourceId, CancellationToken cancellationToken);
    /// <summary>
    /// VC1-A: the earliest row of a spreadsheet with that SHA-256 the team did not discard, or null: the same spreadsheet again is a repeated
    /// document; its single entry (over the quota, not recognized, or repeated) or its discarded rows are not.
    /// </summary>
    Task<FormReceivedDocumentStoredRow?> FindSpreadsheetAsync(string sha256, CancellationToken cancellationToken);
    /// <summary>The inbox's page; a form sorts by its name in the reader's language (<paramref name="culture"/>), as its row shows it.</summary>
    Task<FormReceivedDocumentPageRow> FindPageAsync(ListFormReceivedDocumentsRequest request, string? searchDigits, string culture, DateTime nowUtc,
        CancellationToken cancellationToken);
    /// <summary>The menu's numbers (F38): only the proposed and unclassified documents are counted; the confirmed and discarded counts are zero.</summary>
    Task<FormReceivedDocumentStateCounts> CountAsync(DateTime nowUtc, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormReceivedDocumentEventRow>> ListEventsAsync(Guid documentId, CancellationToken cancellationToken);
    /// <summary>The origin of the responses a reviewer passed from the inbox, by their receipts.</summary>
    Task<IReadOnlyList<FormDocumentOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken);
    /// <summary>The discarded or unclassified documents whose deletion date passed, the oldest first, up to <paramref name="maximum"/>.</summary>
    Task<IReadOnlyList<Guid>> ListExpiredIdsAsync(DateTime nowUtc, int retentionDays, int maximum, CancellationToken cancellationToken);
    /// <summary>F9: the proposed documents for the team that nobody touched for the retention period, the oldest first, up to <paramref name="maximum"/>.</summary>
    Task<IReadOnlyList<Guid>> ListStaleProposedIdsAsync(DateTime nowUtc, int expiryDays, int maximum, CancellationToken cancellationToken);
    /// <summary>Of the given copies, those a document still in the inbox keeps.</summary>
    Task<IReadOnlyList<string>> ListLiveStorageKeysAsync(IReadOnlyCollection<string> storageKeys, CancellationToken cancellationToken);
    /// <summary>The sealed name, culture and schema of the given versions.</summary>
    Task<IReadOnlyList<FormDocumentVersionRow>> ListVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken);
}
