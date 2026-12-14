namespace ArquitecturaBase.Application.Models.StructuredData;

// What an assistant reads of a form it loads by chatting (AB-338, regla 7): the definition without the items of catalogs, and one
// answer per question. BusinessForms builds it (the only builder), and publishing measures its worst case as the engine writes it.
public sealed record StructuredConversationReading(string Form, IReadOnlyList<StructuredConversationQuestion> Questions)
{
    public override string ToString() => "StructuredConversationReading { Content = [REDACTED] }";
}
public sealed record StructuredConversationQuestion(Guid FieldId, string Type, string Label, string? Help, bool Required,
    int? MaxLength, IReadOnlyList<StructuredFormChoice>? Options, int? MinFiles, int? MaxFiles, string? Value = null,
    // The title of the chosen option, at most 30 characters, and the names of the received files, at most 25.
    string? Title = null, IReadOnlyList<string>? Files = null)
{
    public override string ToString() => "StructuredConversationQuestion { Content = [REDACTED] }";
}
// What a load holds for one question: the answer as capture takes it, the title of a chosen option and the names of its files.
public sealed record StructuredConversationAnswer(string? Value, string? Title, IReadOnlyList<string>? Files)
{
    public override string ToString() => "StructuredConversationAnswer { Content = [REDACTED] }";
}
