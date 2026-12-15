namespace ArquitecturaBase.Application.Models.StructuredData;

public sealed record StructuredRecordCaptureRequest(Guid SourceReceiptId, Guid DefinitionId, Guid VersionId,
    Guid ActorUserId, DateTime SubmittedAtUtc, IReadOnlyDictionary<string, string> Answers, IReadOnlyList<StructuredFormCatalogOffer>? Catalogs = null, IReadOnlyList<StructuredRecordFileInput>? Files = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StructuredRecordCaptureOrigin? Origin = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PresentationCulture { get; init; }

    public override string ToString() => "StructuredRecordCaptureRequest { Content = [REDACTED] }";
}

// RejectedRow is the item of a block of the rejected question, from 0; null outside a block.
public sealed record StructuredRecordCaptureResponse(string State, Guid? RecordId, long? Number, string? ErrorCode, Guid? RejectedFieldId = null,
    int? RejectedRow = null)
{
    /// <summary>
    /// Task 9b of the documents: the capture was rejected by a fixed validation of a question (DOC1), so a channel may send the form again
    /// with what the person entered. Task 9c: the receipt keeps it and its replay says it again, so a channel whose own unit of work failed
    /// after the capture still answers; the channel answers once by its own idempotency.
    /// </summary>
    public bool? FixedValidation { get; init; }
    /// <summary>Task 9b: the response a rejected capture repeats (its number and when it was received); task 9c: its replay says it again.</summary>
    public StructuredRecordRepetition? Repetition { get; init; }
    /// <summary>
    /// AB-338 (E4): a conversation's saved response as the person reads it: its number with its form's prefix, the path of the app that
    /// shows it and whether it waits for an approval. Only the capture of a conversation (<c>CaptureConversationAsync</c>) says them.
    /// </summary>
    public StructuredRecordPresentation? Presentation { get; init; }
}

public sealed record StructuredRecordPresentation(string Number, string AppPath, bool AwaitingApproval)
{
    public override string ToString() => "StructuredRecordPresentation { Content = [REDACTED] }";
}

public sealed record StructuredRecordRepetition(string? RecordNumber, DateTime AtUtc);

public sealed record StructuredRecordFileInput(Guid FieldId, int Position, string SourceId, string Type, string Name,
    string ContentType, string Sha256,
    [property: System.Text.Json.Serialization.JsonIgnore] byte[]? Content = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<Stream>? OpenReadStream { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public long Length { get; init; }

    public override string ToString() => "StructuredRecordFileInput { Content = [REDACTED] }";
}
