namespace ArquitecturaBase.Application.Models.StructuredData;

// AB-338: a load as a person reads it. The answers go as the capture takes them, by the key of each question, with the files of each
// question as a count; the culture is the reader's (es or en), and the person of the load is whose catalogs are read.
public sealed record StructuredConversationViewRequest(Guid DefinitionId, Guid VersionId, Guid ActorUserId, string Culture,
    IReadOnlyDictionary<string, string> Answers, IReadOnlyDictionary<Guid, int> FileCounts)
{
    public override string ToString() => "StructuredConversationViewRequest { Content = [REDACTED] }";
}

// The values are those of a saved response, a null one where the question was left empty. A question of files has no value here:
// its files are the channel's.
public sealed record StructuredConversationView(string Form, int RequiredFilled, int RequiredTotal, IReadOnlyList<StructuredRecordReadValue> Values)
{
    public override string ToString() => "StructuredConversationView { Content = [REDACTED] }";
}

/// <summary>A response saved from a load: its number and the state it has now, without values.</summary>
public sealed record StructuredConversationSaved(Guid SourceReceiptId, Guid RecordId, string Number, Guid DefinitionId, Guid VersionId,
    long VersionNumber, string Name, string State)
{
    public override string ToString() => "StructuredConversationSaved { Content = [REDACTED] }";
}
