namespace ArquitecturaBase.Application.Models.StructuredData;

// AB-338: a load as a person reads it. The answers go as the capture takes them, by the key of each question, with the files of each
// question as a count; the culture is the reader's (es or en), and the person of the load is whose catalogs are read.
// Without values, only what a strip says: the name and how many required questions are filled, with no reading of catalogs.
public sealed record StructuredConversationViewRequest(Guid DefinitionId, Guid VersionId, Guid ActorUserId, string Culture,
    IReadOnlyDictionary<string, string> Answers, IReadOnlyDictionary<Guid, int> FileCounts, bool WithValues = true)
{
    public IReadOnlyCollection<Guid>? DefaultFieldIds { get; init; }

    public override string ToString() => "StructuredConversationViewRequest { Content = [REDACTED] }";
}

// The values are those of a saved response, a null one where the question was left empty. A question of files has no value here:
// its files are the channel's. Without values there are no questions.
public sealed record StructuredConversationView(string Form, int RequiredFilled, int RequiredTotal, IReadOnlyList<StructuredConversationViewQuestion> Questions)
{
    public override string ToString() => "StructuredConversationView { Content = [REDACTED] }";
}

/// <summary>A visible question as its summary shows it: in its section, with its value and whether it is the option it starts with.</summary>
public sealed record StructuredConversationViewQuestion(Guid FieldId, string Key, string Type, string Label, object? Value, string? Section,
    bool IsDefault)
{
    public override string ToString() => "StructuredConversationViewQuestion { Content = [REDACTED] }";
}

/// <summary>A response saved from a load: its number and the state it has now, without values.</summary>
public sealed record StructuredConversationSaved(Guid SourceReceiptId, Guid RecordId, string Number, Guid DefinitionId, Guid VersionId,
    long VersionNumber, string Name, string State)
{
    /// <summary>AB-338, E4: the path of the app that shows it, relative to the app; the channel puts its public origin before it.</summary>
    public string AppPath { get; init; } = "";

    public override string ToString() => "StructuredConversationSaved { Content = [REDACTED] }";
}
