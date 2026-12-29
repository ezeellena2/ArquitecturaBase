using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

/// <summary>How a datum of a proposal is marked (DOC3 and DOC5-A): read with doubts, not read, not passing its fixed validation, completed by the server.</summary>
public static class FormDocumentMarks
{
    public const string Doubtful = "doubtful";
    public const string NotRead = "notRead";
    public const string Invalid = "invalid";
    public const string Completed = "completed";
}

// What formularios keeps of a proposal after validating it without AI (decision 8), protected in its document: the outcome, the type
// of document, each candidate with the values of its questions and their marks, and the document or response it repeats.
public sealed record FormDocumentPreparedProposal(string Outcome, string? DocumentType, IReadOnlyList<FormDocumentPreparedCandidate> Candidates)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FormDocumentRepetition? Repetition { get; init; }
    public override string ToString() => "FormDocumentPreparedProposal { Content = [REDACTED] }";
}
public sealed record FormDocumentPreparedCandidate(Guid DefinitionId, Guid VersionId, long DefinitionRevision, IReadOnlyList<FormDocumentPreparedValue> Values)
{
    public override string ToString() => "FormDocumentPreparedCandidate { Content = [REDACTED] }";
}
// A question's value, canonical (null when nothing was read), with its mark; a choice keeps the option's text by language.
public sealed record FormDocumentPreparedValue(Guid FieldId, string Type, string? Value, string? Mark)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ErrorCode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyDictionary<string, string>? Text { get; init; }
    /// <summary>A typed number the inbox is searched by: an amount, an account or CUIT that passes its validation, or the standard's operation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Searchable { get; init; }
    public override string ToString() => "FormDocumentPreparedValue { Content = [REDACTED] }";
}
// Where the same document already is: a response of the form (with its number) or another document of the inbox. VC1-A: a row keeps the
// questions whose data matched a response (the standard's duplicate keys), or the earlier row of its spreadsheet it is equal to (its sheet only
// when the book has more than one, and its number), whose entry is the document.
public sealed record FormDocumentRepetition(DateTime AtUtc, Guid? RecordId, string? RecordNumber, Guid? DocumentId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<Guid>? FieldIds { get; init; }
    /// <summary>O46: the repeated document is the same person's, never loaded, and still waits for them; kept so a replay says the same.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? WaitingForSender { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RowSheet { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? RowNumber { get; init; }
    public override string ToString() => "FormDocumentRepetition { Content = [REDACTED] }";
}

// A form a document can be read for: its active version, sealed reading and the standard it came from.
public sealed record FormDocumentFormRow(Guid DefinitionId, Guid VersionId, long DefinitionRevision, string Prefix, string NameJson, string Culture,
    string SchemaJson, string? DocumentReadingJson, string? StandardKey, int? StandardVersion, string? StandardBindingsJson, bool ChannelForm)
{
    public long VersionNumber { get; init; }
    public string SubmitLabelJson { get; init; } = "{}";
    public int QuestionCount { get; init; }
    public string? Icon { get; init; }
    public override string ToString() => "FormDocumentFormRow { Content = [REDACTED] }";
}
public sealed record FormDocumentCatalogNameRow(Guid CatalogId, string NameJson, string OriginalCulture);
// A version a proposal was prepared for: its form, sealed name, culture and schema.
public sealed record FormDocumentVersionRow(Guid VersionId, Guid DefinitionId, string NameJson, string Culture, string SchemaJson)
{
    public override string ToString() => "FormDocumentVersionRow { Content = [REDACTED] }";
}
// An active option of a catalog found by a lookup or by the entity code of an account, with its texts.
public sealed record FormDocumentCatalogItemRow(Guid ItemId, string Code, string? TextEs, string? TextEn)
{
    public override string ToString() => "FormDocumentCatalogItemRow { Content = [REDACTED] }";
}
// A repetition as the reader finds it: a response of the form or a document of the inbox, the earliest first.
public sealed record FormDocumentRepetitionRow(DateTime AtUtc, Guid? RecordId, long? Number, Guid? DocumentId);
// A datum that marks a repeated document (the standard's duplicate keys), with its question, type and canonical value.
public sealed record FormDocumentRepetitionKey(Guid FieldId, string Type, string Value)
{
    public override string ToString() => "FormDocumentRepetitionKey { Content = [REDACTED] }";
}
// The origin of a response passed from the inbox: who passed it, when, and the document with its file's name.
public sealed record FormDocumentOriginRow(Guid SourceReceiptId, Guid ReviewerUserId, string? ReviewerName, DateTime ReviewedAtUtc, Guid DocumentId,
    string FileName)
{
    /// <summary>VC1-A: of a row, its sheet (only when the book has more than one), its number and when its spreadsheet arrived.</summary>
    public string? SheetName { get; init; }
    public int? RowNumber { get; init; }
    public DateTime? ReceivedAtUtc { get; init; }
    public override string ToString() => "FormDocumentOriginRow { Content = [REDACTED] }";
}

public sealed record FormReceivedDocumentStoredRow(Guid Id, string ChannelId, string SourceId, Guid SenderUserId, string? SenderName,
    DateTime ReceivedAtUtc, string? StorageKey, string FileName, string MediaType, long? Size, string? Sha256, int? Pages,
    byte[]? ProtectedReading, byte[]? ProtectedProposal, Guid? DefinitionId, Guid? VersionId, string? DefinitionNameJson, string? Prefix,
    ArquitecturaBase.Domain.Modules.BusinessForms.Documents.FormReceivedDocumentState State, string? ReasonCode, string? DocumentType, Guid? RecordId, long? RecordNumber, Guid? ReviewedByUserId, string? ReviewerName,
    DateTime? ReviewedAtUtc, DateTime? ReplyExpiresAtUtc, bool NotSendable, DateTime? DeleteAfterUtc, Guid? ExtractionRequestId,
    Guid? ExtractionDefinitionId, DateTime? ExtractionRequestedAtUtc, long Revision)
{
    /// <summary>Who asked for the extraction that runs, in which language and time zone: the context its operation is read with.</summary>
    public Guid? ExtractionActorUserId { get; init; }
    public string? ExtractionCulture { get; init; }
    public string? ExtractionTimeZoneId { get; init; }
    /// <summary>F31: the context sealed with the extraction, as JSON; null before it was kept.</summary>
    public string? ExtractionContextJson { get; init; }
    /// <summary>VC1-A: a row's sheet (only when the book has more than one) and number, both null in a document; why it was not sent.</summary>
    public string? SheetName { get; init; }
    public int? RowNumber { get; init; }
    public ArquitecturaBase.Domain.Modules.BusinessForms.Documents.FormReceivedDocumentNotSentReason? NotSentReason { get; init; }
    public int? RowOrder { get; init; }
    public ArquitecturaBase.Domain.Modules.BusinessForms.Documents.FormReceivedDocumentRowKind? RowKind { get; init; }
    public override string ToString() => "FormReceivedDocumentStoredRow { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentDecisionRow(Guid DocumentId, byte[] ProtectedDetail)
{
    public override string ToString() => "FormReceivedDocumentDecisionRow { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentEventRow(Guid Id, DateTime AtUtc, string Kind, Guid? ActorUserId, string? ActorName, byte[]? ProtectedDetail)
{
    public override string ToString() => "FormReceivedDocumentEventRow { Content = [REDACTED] }";
}
// How many documents are in each state with the list's other filters; ForReview are the proposed ones nobody waits for.
public sealed record FormReceivedDocumentStateCounts(int Proposed, int ForReview, int Unclassified, int Confirmed, int Discarded);
// A form of the «Formulario» filter (by its active version's name, or its document's version) and a person of «Mandó», with how many
// documents each has under the list's other filters.
public sealed record FormReceivedDocumentFormFacetRow(Guid DefinitionId, string? NameJson, int Count);
public sealed record FormReceivedDocumentSenderFacetRow(Guid UserId, string? DisplayName, int Count);
// Each facet keeps at most 100 (always with the one selected) and says when it left some out.
public sealed record FormReceivedDocumentPageRow(IReadOnlyList<FormReceivedDocumentStoredRow> Items, int TotalCount, FormReceivedDocumentStateCounts Counts,
    IReadOnlyList<FormReceivedDocumentFormFacetRow> Forms, bool FormsTruncated, IReadOnlyList<FormReceivedDocumentSenderFacetRow> Senders,
    bool SendersTruncated)
{
    /// <summary>The groups of similar unclassified documents (DOC6), under the page's other filters.</summary>
    public IReadOnlyList<FormReceivedDocumentGroupRow> Groups { get; init; } = [];
    public override string ToString() => "FormReceivedDocumentPageRow { Content = [REDACTED] }";
}
// A form with reading on a reviewer can change a document to: only what names it.
public sealed record FormDocumentFormNameRow(Guid DefinitionId, string NameJson, string Culture);

/// <summary>
/// The inbox, page by page, newest first: by form, by who sent it, by when it arrived (instants, the upper one exclusive, as the sheet)
/// and by state (proposed, forReview, unclassified, confirmed or discarded), and searched by the numbers read (an amount with or without
/// separators, a CUIT, an account or an operation, only its digits). Several forms, senders or states bring the documents of any of them.
/// </summary>
public sealed record ListFormReceivedDocumentsRequest : PagedRequest
{
    /// <summary>Every column with a datum, by the id of its column in the front (OT1-C, 2026-11-22); without one, the newest first. The data
    /// read (one column per question) live in the protected proposal and do not sort.</summary>
    public static readonly IReadOnlyCollection<string> SortableFields = ["receivedAtUtc", "document", "sender", "form", "state", "deleteAfterUtc", "record"];
    public static readonly IReadOnlyCollection<string> KnownStates = ["proposed", "forReview", "unclassified", "confirmed", "discarded"];
    public IReadOnlyList<Guid> DefinitionIds { get; init; } = [];
    public IReadOnlyList<Guid> SenderUserIds { get; init; } = [];
    public DateTime? ReceivedFromUtc { get; init; }
    public DateTime? ReceivedToUtc { get; init; }
    public IReadOnlyList<string> States { get; init; } = [];
    public override string ToString() => "ListFormReceivedDocumentsRequest { Content = [REDACTED] }";
}
public sealed record ReviewFormReceivedDocumentRequest(long? ExpectedRevision);
public sealed record ChangeFormReceivedDocumentFormRequest(Guid? RequestId, Guid? DefinitionId, long? ExpectedRevision);
/// <summary>F13: <paramref name="ConfirmRepeated"/> is the reviewer's mark that they saw the response it repeats and pass it anyway.</summary>
public sealed record PassFormReceivedDocumentRequest(Guid? RequestId, Guid? VersionId, long? ExpectedRevision, IReadOnlyList<FormEntryAnswer>? Answers,
    bool ConfirmRepeated = false)
{
    public override string ToString() => "PassFormReceivedDocumentRequest { Content = [REDACTED] }";
}

public sealed record FormReceivedDocumentPersonResponse(Guid UserId, string? DisplayName);
public sealed record FormReceivedDocumentFormResponse(Guid DefinitionId, string Name);
public sealed record FormReceivedDocumentRecordReference(Guid RecordId, string Number);
// Stored: whether the inbox keeps a copy of it to open; a file that cannot be opened may be kept without one (task 8), and then its size
// is null when it was never known (over the limit before its bytes arrived).
public sealed record FormReceivedDocumentFileInfoResponse(string Name, string MediaType, long? Size, int? Pages, bool Stored);
// A datum the list shows to find a document: the question and its value as read.
public sealed record FormReceivedDocumentHighlightResponse(Guid FieldId, string Label, string Value)
{
    public override string ToString() => "FormReceivedDocumentHighlightResponse { Content = [REDACTED] }";
}
// ReplyExpiresAtUtc: until when its person is waited for in the channel, null when nobody is (DOC5-A, VC1-A).
public sealed record FormReceivedDocumentListItemResponse(Guid Id, DateTime ReceivedAtUtc, string ChannelId, FormReceivedDocumentPersonResponse Sender,
    FormReceivedDocumentFormResponse? Form, string State, bool ForReview, DateTime? ReplyExpiresAtUtc, string? ReasonCode, string? DocumentType,
    FormReceivedDocumentRecordReference? Record, FormReceivedDocumentFileInfoResponse File, IReadOnlyList<FormReceivedDocumentHighlightResponse> Highlights,
    DateTime? DeleteAfterUtc, long Revision)
{
    /// <summary>VC1-A: only a row of a spreadsheet, whose file is the spreadsheet; omitted for a document.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FormReceivedDocumentRowResponse? Row { get; init; }
    public override string ToString() => "FormReceivedDocumentListItemResponse { Content = [REDACTED] }";
}
// A row of a spreadsheet: its sheet, only when the book has more than one (null otherwise), and its number as Excel numbers it.
public sealed record FormReceivedDocumentRowResponse(string? Sheet, int Number);
// A cell with content of a row as it came, with the header of its column (its letter when that header is empty).
public sealed record FormReceivedDocumentRowCellResponse(string Header, string Value)
{
    public override string ToString() => "FormReceivedDocumentRowCellResponse { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentFormFacetResponse(Guid DefinitionId, string Name, int Count);
public sealed record FormReceivedDocumentSenderFacetResponse(Guid UserId, string? DisplayName, int Count);
// The options of the «Formulario» and «Mandó» filters, each counted under the list's other filters, with whether more were left out.
public sealed record FormReceivedDocumentFacetsResponse(IReadOnlyList<FormReceivedDocumentFormFacetResponse> Forms, bool FormsTruncated,
    IReadOnlyList<FormReceivedDocumentSenderFacetResponse> Senders, bool SendersTruncated);
// Groups (DOC6): the notice of similar documents, the largest first. DiscardedRetentionDays: «Borrar los descartados» of Configuración ›
// Formularios (RC1-A), for the help of the inbox.
public sealed record FormReceivedDocumentsPageResponse(IReadOnlyList<FormReceivedDocumentListItemResponse> Items, int Page, int PageSize, int TotalCount,
    FormReceivedDocumentStateCounts Counts, FormReceivedDocumentFacetsResponse Facets, IReadOnlyList<FormReceivedDocumentGroupResponse> Groups,
    int DiscardedRetentionDays)
{
    public override string ToString() => "FormReceivedDocumentsPageResponse { Content = [REDACTED] }";
}
// The menu's counter: the ones waiting for someone of the team, proposed for review here and unclassified.
public sealed record FormReceivedDocumentCountsResponse(int ForReview, int Unclassified, int Total);

public sealed record FormReceivedDocumentReadingResponse(string Readability, string? Problem, string? Language, string Text, bool Truncated)
{
    public override string ToString() => "FormReceivedDocumentReadingResponse { Content = [REDACTED] }";
}
// Options: what a choice can take when a reviewer can still act on the document (its own options, or the catalog ones the person who sent
// it could choose), empty otherwise; null for any other type. OptionsUnavailable: why a catalog choice a reviewer can act on lists none.
public sealed record FormReceivedDocumentValueResponse(Guid FieldId, string Label, string Type, bool Required, string? Value, string? Text, string? Mark,
    string? ErrorCode, IReadOnlyList<FormReceivedDocumentOptionResponse>? Options, FormReceivedDocumentOptionsUnavailableResponse? OptionsUnavailable)
{
    public override string ToString() => "FormReceivedDocumentValueResponse { Content = [REDACTED] }";
}
// Group: the text of the value it is listed under in a question that chooses first by a field (LD1-A); null otherwise.
public sealed record FormReceivedDocumentOptionResponse(Guid Id, string Text, string? Group)
{
    public override string ToString() => "FormReceivedDocumentOptionResponse { Content = [REDACTED] }";
}
/// <summary>
/// Why a catalog choice a reviewer can act on lists no options: <c>tooMany</c> (the sender's list passes 200, so it is searched) or
/// <c>missingData</c> (the sender lacks the datum the catalog filters by, named in <see cref="Datum"/> in the reader's language, which the
/// team completes in «Datos de personas» before passing it).
/// </summary>
public sealed record FormReceivedDocumentOptionsUnavailableResponse(string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Datum = null)
{
    public const string TooMany = "tooMany";
    public const string MissingData = "missingData";
}
/// <summary>Searching the sender's list of a catalog choice of the document's current form: the question and what was typed.</summary>
public sealed record SearchFormReceivedDocumentOptionsRequest(Guid? FieldId, string? Search)
{
    public override string ToString() => "SearchFormReceivedDocumentOptionsRequest { Search = [REDACTED] }";
}
/// <summary>The first options of the sender's list that match (at most 50), and whether more do.</summary>
public sealed record FormReceivedDocumentOptionsResponse(IReadOnlyList<FormReceivedDocumentOptionResponse> Items, bool Truncated)
{
    public override string ToString() => "FormReceivedDocumentOptionsResponse { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentCandidateResponse(Guid DefinitionId, Guid VersionId, string Name, IReadOnlyList<FormReceivedDocumentValueResponse> Values)
{
    public override string ToString() => "FormReceivedDocumentCandidateResponse { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentProposalResponse(string Outcome, string? DocumentType, IReadOnlyList<FormReceivedDocumentCandidateResponse> Candidates,
    FormReceivedDocumentRepetitionResponse? Repetition)
{
    public override string ToString() => "FormReceivedDocumentProposalResponse { Content = [REDACTED] }";
}
// Where the same document already is: a response (with its number) or another entry of the inbox. VC1-A: of a row, the questions whose data
// matched, as the reader names them, or the earlier row of its spreadsheet it is equal to, whose entry is the document; each omitted otherwise.
public sealed record FormReceivedDocumentRepetitionResponse(DateTime AtUtc, Guid? RecordId, string? RecordNumber, Guid? DocumentId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<string>? Labels { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public FormReceivedDocumentRowResponse? Row { get; init; }
    public override string ToString() => "FormReceivedDocumentRepetitionResponse { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentExtractionInfoResponse(Guid RequestId, Guid DefinitionId, DateTime RequestedAtUtc);
public sealed record FormReceivedDocumentEventResponse(DateTime AtUtc, string Kind, FormReceivedDocumentPersonResponse? Actor, string? Detail)
{
    public override string ToString() => "FormReceivedDocumentEventResponse { Content = [REDACTED] }";
}
// Forms: the active forms with reading a reviewer can change it to, in their language; empty without «Revisar documentos».
public sealed record FormReceivedDocumentDetailResponse(FormReceivedDocumentListItemResponse Document, FormReceivedDocumentReadingResponse? Reading,
    FormReceivedDocumentProposalResponse? Proposal, FormReceivedDocumentExtractionInfoResponse? Extraction,
    IReadOnlyList<FormReceivedDocumentEventResponse> History, bool CanReview, IReadOnlyList<FormReceivedDocumentFormResponse> Forms)
{
    /// <summary>VC1-A: a row brings its cells with content instead of the reading of a document; omitted for a document.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<FormReceivedDocumentRowCellResponse>? RowCells { get; init; }
    public override string ToString() => "FormReceivedDocumentDetailResponse { Content = [REDACTED] }";
}
// A change of form while it runs (pending), after it (completed, with the document as it stayed) or when it failed, with its code.
public sealed record FormReceivedDocumentExtractionResponse(Guid RequestId, string State, string? FailureCode)
{
    public int? TurnTimeoutSeconds { get; init; }
    public override string ToString() => "FormReceivedDocumentExtractionResponse { Content = [REDACTED] }";
}
public sealed record FormReceivedDocumentRecordResponse(Guid DocumentId, Guid RecordId, string Number, string State);
public sealed record FormReceivedDocumentFileResponse(Stream Content, string ContentType, string FileName)
{
    public override string ToString() => "FormReceivedDocumentFileResponse { Content = [REDACTED] }";
}

// The registration of a document as the inbox service receives it from its channel port, with the copy it made.
internal sealed record FormReceivedDocumentRegistration(Guid Id, StructuredDocumentRegistrationRequest Request, string StorageKey)
{
    public override string ToString() => "FormReceivedDocumentRegistration { Content = [REDACTED] }";
}
