namespace ArquitecturaBase.Application.Models.StructuredData;

// AB-338, E4 (rules 3 and 7): a load as its turn needs it. The answers go as the capture takes them, by the key of each question, with
// the names of the files of each question; the changes are what the assistant proposed, by the FieldId it read (a null value empties
// the question). The culture is the conversation's (es or en) and the person of the load is whose catalogs are read.
public sealed record StructuredConversationProposalRequest(Guid DefinitionId, Guid VersionId, Guid ActorUserId, string Culture,
    IReadOnlyDictionary<string, string> Answers, IReadOnlyDictionary<Guid, IReadOnlyList<string>> Files,
    IReadOnlyList<StructuredConversationChange> Changes)
{
    /// <summary>The load's first proposal: only then the option a catalog question starts with fills it, so emptying it stays.</summary>
    public bool Starting { get; init; }

    /// <summary>Questions whose current value is still the untouched default option from when the load started or moved.</summary>
    public IReadOnlyCollection<Guid>? DefaultFieldIds { get; init; }

    /// <summary>CC-D10: new questions in a version move whose initial catalog default option should fill when empty.</summary>
    public IReadOnlyCollection<Guid>? FillDefaultFieldIds { get; init; }

    public override string ToString() => "StructuredConversationProposalRequest { Content = [REDACTED] }";
}

public sealed record StructuredConversationChange(Guid FieldId, string? Value)
{
    public override string ToString() => "StructuredConversationChange { Value = [REDACTED] }";
}

// What the owner made of it: the reading the assistant gets (the one builder of E3), the answers the load keeps, what each visible
// question shows, and each change it did not take, with its question and a stable code that says why.
public sealed record StructuredConversationProposal(StructuredConversationReading Reading, IReadOnlyDictionary<string, string> Answers,
    IReadOnlyList<StructuredConversationLine> Lines, IReadOnlyList<StructuredConversationProblem> Problems)
{
    /// <summary>The emoji of the form: only for the messages, so the reading the assistant gets keeps its measured size.</summary>
    public string? FormIcon { get; init; }
    /// <summary>The name of the form as the channel writes it, with its emoji.</summary>
    public string FormTitle => StructuredFormTitle.With(FormIcon, Reading.Form);
    public override string ToString() => "StructuredConversationProposal { Content = [REDACTED] }";
}

// A visible question in the order of the version: its value as the person reads it (null when empty), the section it is in, and
// whether it is required, starts with the catalog's option, is computed by the owner, and the options to ask it with when it has up
// to ten. Files are the channel's: a question of files has no value here.
public sealed record StructuredConversationLine(Guid FieldId, string Key, string Type, string Label, string? Section, bool Required,
    string? Display, bool IsDefault, bool IsComputed, IReadOnlyList<StructuredConversationOption>? Options)
{
    public override string ToString() => "StructuredConversationLine { Content = [REDACTED] }";
}

public sealed record StructuredConversationOption(Guid Id, string Title)
{
    public override string ToString() => "StructuredConversationOption { Title = [REDACTED] }";
}

public sealed record StructuredConversationProblem(Guid FieldId, string Code)
{
    public override string ToString() => "StructuredConversationProblem { Content = [REDACTED] }";
}
