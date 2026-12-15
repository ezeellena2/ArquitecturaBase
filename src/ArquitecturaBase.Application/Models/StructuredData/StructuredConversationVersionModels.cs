namespace ArquitecturaBase.Application.Models.StructuredData;

/// <summary>
/// CC-D10 (AB-338): the version a form is conversed in now and what of a load follows in it: the answers of the questions that stay,
/// by their key in that version, and the questions with files that stay, with the type each one has in that version.
/// </summary>
public sealed record StructuredConversationVersionMove(Guid VersionId, IReadOnlyDictionary<string, string> Answers,
    IReadOnlyDictionary<Guid, string> FileTypes)
{
    public IReadOnlyList<Guid> FileFieldIds => [.. FileTypes.Keys];

    /// <summary>CC-D10: questions of the new version that were not in the previous one, so their initial catalog default fills.</summary>
    public IReadOnlyList<Guid> NewFieldIds { get; init; } = [];

    public override string ToString() => "StructuredConversationVersionMove { Answers = [REDACTED] }";
}
