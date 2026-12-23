using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

public sealed record FormResponseVersionRow(Guid Id, long Number, string NameJson, string SchemaJson,
    string OriginalCulture, IReadOnlyList<string> PublishedCultures)
{
    public string DisplayCulture(string requestedCulture) => PublishedCultures.Contains(requestedCulture, StringComparer.Ordinal)
        ? requestedCulture : OriginalCulture;
}
public sealed record FormRecordReadBatch(IReadOnlyList<FormRecordStoredRow> Rows, IReadOnlyDictionary<Guid, FormResponseVersionRow> Versions);
public sealed record FormResponseDefinitionRow(Guid Id, string Prefix, Guid ActiveVersionId, IReadOnlyList<FormResponseVersionRow> Versions, bool HasApproval = false, IReadOnlyDictionary<Guid, string>? CatalogValueTypes = null,
    IReadOnlyDictionary<Guid, IReadOnlyList<FormResponseCatalogFieldRow>>? CatalogFields = null)
{
    public IReadOnlyDictionary<Guid, FormResponseVersionRow> VersionsById { get; } = Versions.ToDictionary(version => version.Id);
    public IReadOnlyDictionary<Guid, FormVersionSchema> Schemas { get; } = Versions.ToDictionary(version => version.Id,
        version => JsonSerializer.Deserialize<FormVersionSchema>(version.SchemaJson, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The stored form schema is invalid."));
    /// <summary>The current name of each catalog of the questions, by language, read in the same batch as their types (DOC7-A).</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string>>? CatalogNames { get; init; }
    /// <summary>DOC1: the standard of the library the form came from, its version and its sealed bound map (datum → field id).</summary>
    public string? StandardKey { get; init; }
    public int? StandardVersion { get; init; }
    public string? StandardBindingsJson { get; init; }
}
public sealed record FormResponseOption(Guid Id, string Label);
public sealed record FormResponseColumn(Guid FieldId, string Type, string Label, long IntroducedInVersion, IReadOnlyList<FormResponseOption> Options,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ValueType = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FormResponseCatalogField>? Fields = null,
    // The questions of a block of rows, in their order; omitted outside a block.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FormResponseColumn>? Questions = null);
public sealed record FormResponseCell(Guid FieldId, string Type, string State, object? Value)
{
    public override string ToString() => "FormResponseCell { Value = [REDACTED] }";
}
/// <summary>An item of a block of rows in the sheet: one cell per question of the block's column, in its order.</summary>
public sealed record FormResponseRowCells(IReadOnlyList<FormResponseCell> Cells)
{
    public override string ToString() => "FormResponseRowCells { Cells = [REDACTED] }";
}
public sealed record FormResponseRow(Guid Id, Guid VersionId, long VersionNumber, string Number, DateTime SubmittedAtUtc,
    FormAuthorResponse Actor, string Channel, IReadOnlyList<FormResponseCell> Cells, string State = "Received", bool HasPdf = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Corrected = false)
{
    /// <summary>RE1-A: the canonical value of each datum of its results, by the id of its column; omitted without results.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string?>? Results { get; init; }
    /// <summary>F2: some action of the response failed or is in doubt waiting for a person (the column «Reglas»); omitted when false.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasUnresolvedActions { get; init; }
    public override string ToString() => "FormResponseRow { Content = [REDACTED] }";
}
public sealed record FormResponseSheetResponse(Guid DefinitionId, string Name, string Prefix, long ActiveVersionNumber,
    IReadOnlyList<FormResponseColumn> Columns, IReadOnlyList<FormResponseVersionResponse> Versions, PagedResult<FormResponseRow> Records, bool HasApproval = false)
{
    /// <summary>RE1-A: a column per datum of the results external actions left in this form's responses; omitted without results.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FormResponseResultColumn>? ResultColumns { get; init; }
    /// <summary>
    /// F2: the form's current responses, not voided, with actions to resolve, whatever the bar filters (the tab «Por resolver»). Only for
    /// whoever manages rules and sees every response, and only once the form ran some action; omitted otherwise.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? UnresolvedActionCount { get; init; }
}
public sealed record FormResponseVersionResponse(Guid Id, long Number);
public sealed record ListFormRecordsRequest : PagedRequest
{
    /// <summary>
    /// Every column with one datum, by the id of its column in the front (OT1-C): a question with <see cref="SortFieldId"/>, a field of
    /// its catalog with <see cref="SortCatalogFieldId"/> and a result with <see cref="SortResultId"/>.
    /// </summary>
    public static readonly IReadOnlyCollection<string> SortableFields =
        ["number", "corrected", "submittedAtUtc", "actor", "channel", "state", "rules", "field", "catalogField", "result"];
    public long? UpToNumber { get; init; }
    /// <summary>The responses in any of these states; «Voided» is the only way to list voided ones, apart from <see cref="IncludeVoided"/>.</summary>
    public IReadOnlyList<string> States { get; init; } = [];
    /// <summary>Voided responses too, when no state is chosen: the Excel's «Incluir las anuladas».</summary>
    public bool IncludeVoided { get; init; }
    /// <summary>Only responses loaded in the app (true) or only those received through a channel (false).</summary>
    public bool? EnteredInApp { get; init; }
    /// <summary>F2: only responses with actions to resolve (true) or only those without (false); see <c>BusinessFormActionRun.Unresolved</c>.</summary>
    public bool? UnresolvedActions { get; init; }
    public Guid? SortFieldId { get; init; }
    /// <summary>With <c>catalogField</c>: the field of the catalog of <see cref="SortFieldId"/>, a question of one option (OT1-C).</summary>
    public Guid? SortCatalogFieldId { get; init; }
    /// <summary>With <c>result</c>: the id of a result column, <c>&lt;source&gt;.&lt;key&gt;</c> (RE1-A), as the sheet names it.</summary>
    public string? SortResultId { get; init; }
    public IReadOnlyList<Guid> VersionIds { get; init; } = [];
    public IReadOnlyList<Guid> ActorIds { get; init; } = [];
    /// <summary>Only this person's responses, also in the options of every count: whoever only loads (CW6-C). Never from the client.</summary>
    public Guid? OwnerUserId { get; init; }
    public DateTime? ReceivedFromUtc { get; init; }
    /// <summary>Exclusive upper bound of the received interval.</summary>
    public DateTime? ReceivedToUtc { get; init; }
    public IReadOnlyList<FormRecordCondition> Conditions { get; init; } = [];
    public string DisplayCulture { get; init; } = "es";
    public override string ToString() => "ListFormRecordsRequest { Content = [REDACTED] }";
}
public sealed record FormRecordCondition(Guid FieldId, string Operator, IReadOnlyList<string>? Values)
{
    public override string ToString() => "FormRecordCondition { Values = [REDACTED] }";
}
public sealed record FormResponseStoredRow(FormRecordStoredRow Record, DateTime SubmittedAtUtc, FormAuthorResponse Actor, DateTime CreatedAtUtc = default, string State = "Received", bool HasPdf = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public FormResponseVersionRow? Version { get; init; }
    /// <summary>Whether the response has an issuance that applied (also its reversal): the zone «Comprobante» of the detail.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasIssuance { get; init; }
    /// <summary>F2: some action of the response is to resolve (<c>BusinessFormActionRun.Unresolved</c>); read with the sheet's page.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasUnresolvedActions { get; init; }
    public string? CaptureOriginJson { get; init; }
    public FormAuthorResponse? CaptureOperator { get; init; }
    /// <summary>The first version's receipt when this is a correction: the channel and who answered come from it.</summary>
    public Guid? OriginalReceiptId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid OriginReceiptId => OriginalReceiptId ?? Record.SourceReceiptId;
    /// <summary>The version this correction replaced; null for a response as it arrived.</summary>
    public Guid? ReplacesRecordId { get; init; }
    /// <summary>The correction that replaced this version; null while it is current.</summary>
    public Guid? ReplacedByRecordId { get; init; }
    public override string ToString() => "FormResponseStoredRow { Content = [REDACTED] }";
}

public sealed record FormResponseDetailRow(FormResponseStoredRow Response, IReadOnlyList<FormRecordResultRow> Results,
    bool EnteredInApp, bool HasSuggestionChain, bool ReaderIsActive, FormResponseEntryContextRow EntryContext)
{
    public override string ToString() => "FormResponseDetailRow { Content = [REDACTED] }";
}

public sealed record FormResponseEntryContextRow(FormEntryDefinitionRow Definition, string? CurrentRulesJson, string? CurrentPdfDesignJson)
{
    public override string ToString() => "FormResponseEntryContextRow { Content = [REDACTED] }";
}

public sealed record FormRecordFacetRequest : PagedRequest
{
    public static readonly IReadOnlyCollection<string> SortableFields = ["label"];
    public ListFormRecordsRequest Filter { get; init; } = new();
    public string Dimension { get; init; } = "version";
    public Guid? FieldId { get; init; }
    public override string ToString() => "FormRecordFacetRequest { Content = [REDACTED] }";
}
public sealed record FormResponseFacetOptionResponse(string Id, string Label, int Count);
public sealed record FormResponseFacetLabelResponse(string Id, string Label);

public sealed record FormResponseDetailResponse(Guid Id, Guid DefinitionId, Guid VersionId, long VersionNumber, string Number, string Name,
    DateTime SubmittedAtUtc, FormAuthorResponse Actor, string Channel, StructuredRecordOrigin? Origin,
    IReadOnlyList<StructuredRecordReadValue> Values, IReadOnlyList<FormResponseHistoryResponse> History)
{
    public FormResponseAssistanceResponse? Assistance { get; init; }
    public IReadOnlyList<FormResponseChainRecordResponse> Chain { get; init; } = [];
    // Omitted when they do not apply: a response as it arrived, current and not voided, keeps the body it had.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormResponseCorrectionResponse? Correction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormResponseReplacementResponse? ReplacedBy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormResponseVoidResponse? Void { get; init; }
    /// <summary>Whether the person reading it may correct or void it now (decision 8); the server checks again. Omitted when false.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CanAmend { get; init; }
    /// <summary>What external actions returned (RE1-A), in the order they were recorded; omitted when there is none.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FormResponseResultResponse>? Results { get; init; }
    /// <summary>
    /// Whether the response has an issuance (one that applied, or a result it left): the zone «Comprobante» keeps its place while
    /// the flow, read apart, arrives. Omitted when false.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasIssuance { get; init; }
    /// <summary>VF1-A: the response in the shape of its own version, as the app loads it, to read it with the same form.</summary>
    public required FormResponseEntryResponse Entry { get; init; }
}
/// <summary>
/// A response's version as the app loads it, described for whoever answered, with the answers and files in its shape: what a
/// correction opens, on the response's own version instead of the active one.
/// </summary>
public sealed record FormResponseEntryResponse(FormEntryResponse Entry, IReadOnlyList<FormEntryCorrectionAnswer> Answers,
    IReadOnlyList<FormEntryCorrectionFile> Files)
{
    public override string ToString() => "FormResponseEntryResponse { Content = [REDACTED] }";
}
public sealed record FormResponseHistoryResponse(string Kind, DateTime AtUtc, FormAuthorResponse? Actor)
{
    /// <summary>
    /// W3 (task 24): the questions the location or the contact the person shared completed, by the labels of the version; omitted in
    /// every other event, also in the location asked before the form (W1-A).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Questions { get; init; }
}

/// <summary>A correction: who and why, and how the version it replaced had ended (its decision and its PDF).</summary>
public sealed record FormResponseCorrectionResponse(Guid PreviousRecordId, DateTime AtUtc, FormAuthorResponse By, string Reason,
    string PreviousState, DateTime? PreviousDecidedAtUtc, FormAuthorResponse? PreviousDecidedBy, DateTime? PreviousPdfAtUtc)
{
    public override string ToString() => "FormResponseCorrectionResponse { Reason = [REDACTED] }";
}
/// <summary>A replaced version: the correction that stands for it now.</summary>
public sealed record FormResponseReplacementResponse(Guid RecordId, DateTime AtUtc);
/// <summary>A voided response: who, when and why.</summary>
public sealed record FormResponseVoidResponse(DateTime AtUtc, FormAuthorResponse By, string Reason)
{
    public override string ToString() => "FormResponseVoidResponse { Reason = [REDACTED] }";
}
public sealed record FormResponseAmendmentRow(FormResponseCorrectionResponse? Correction, FormResponseReplacementResponse? ReplacedBy,
    FormResponseVoidResponse? Void)
{
    /// <summary>The code of the reason of a void the system decided («No se emitió»), read in the language of the request; null otherwise.</summary>
    public string? VoidReasonCode { get; init; }
}

public sealed record FormResponseCatalogFieldRow(Guid Id, string Key, IReadOnlyDictionary<string, string> Name, string Type, string Role);
public sealed record FormResponseCatalogField(Guid FieldId, string Key, string Label, string Type, string Role);
