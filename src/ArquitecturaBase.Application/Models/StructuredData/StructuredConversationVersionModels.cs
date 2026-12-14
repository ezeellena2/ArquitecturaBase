namespace ArquitecturaBase.Application.Models.StructuredData;

/// <summary>
/// CC-D10 (AB-338): the version a form is conversed in now and what of a load follows in it: the answers of the questions that stay,
/// by their key in that version, and the questions with files that stay.
/// </summary>
public sealed record StructuredConversationVersionMove(Guid VersionId, IReadOnlyDictionary<string, string> Answers, IReadOnlyList<Guid> FileFieldIds)
{
    public override string ToString() => "StructuredConversationVersionMove { Answers = [REDACTED] }";
}
