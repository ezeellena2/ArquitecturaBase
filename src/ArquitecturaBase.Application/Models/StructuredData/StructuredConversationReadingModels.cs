namespace ArquitecturaBase.Application.Models.StructuredData;

// What an assistant reads of a form it loads by chatting (AB-338, regla 7): the definition without the items of catalogs, and one
// value per question. Publishing measures its worst case as the engine writes it, so the reading that loads it keeps this shape.
public sealed record StructuredConversationReading(string Form, IReadOnlyList<StructuredConversationQuestion> Questions)
{
    public override string ToString() => "StructuredConversationReading { Content = [REDACTED] }";
}
public sealed record StructuredConversationQuestion(Guid FieldId, string Type, string Label, string? Help, bool Required,
    int? MaxLength, IReadOnlyList<StructuredFormChoice>? Options, int? MinFiles, int? MaxFiles, string? Value = null)
{
    public override string ToString() => "StructuredConversationQuestion { Content = [REDACTED] }";
}
