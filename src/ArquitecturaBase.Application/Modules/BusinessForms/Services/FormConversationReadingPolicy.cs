using System.Text;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

// Regla 7 (AB-338): the one builder of what an assistant reads of a form it loads by chatting, used by the measure of publishing
// and by the load itself. Texts that are not answers are bounded; written answers go whole, up to their MaxLength.
internal static class FormConversationReadingPolicy
{
    // The state of the engine's envelope, {state, payload}, that the measure assumes.
    public const string State = "read";
    public const int TitleChars = BusinessFormCatalogItem.MaxTextLength;
    public const int FileNameChars = 25;
    // The worst case of a character in the JSON the engine writes (\uXXXX), and of a written number.
    private const char Widest = 'é';
    private const int NumberChars = 30;

    public static StructuredConversationReading Build(FormDefinitionResponse form, string culture,
        IReadOnlyDictionary<Guid, StructuredConversationAnswer>? answers = null) =>
        Build(form.Name, form.Draft.Fields, form.Draft.Culture, culture, answers);

    // E4: the same reading of a sealed version, with its name, its questions and its original culture.
    public static StructuredConversationReading Build(IReadOnlyDictionary<string, string> name, IReadOnlyList<CanonicalFormField> fields,
        string originalCulture, string culture, IReadOnlyDictionary<Guid, StructuredConversationAnswer>? answers = null)
    {
        string Text(IReadOnlyDictionary<string, string> texts) =>
            texts.TryGetValue(culture, out var text) && !string.IsNullOrWhiteSpace(text) ? text : texts[originalCulture];
        var questions = fields.Where(field => field.Type != "group" && field.Repeated != true).Select(field =>
        {
            var answer = answers?.GetValueOrDefault(field.FieldId);
            return new StructuredConversationQuestion(field.FieldId, field.Type, Text(field.Label),
                field.Help is { Count: > 0 } help ? help.GetValueOrDefault(culture) ?? help.GetValueOrDefault(originalCulture) : null,
                field.Required, field.MaxLength,
                field.Options?.Select(option => new StructuredFormChoice(option.ChoiceId,
                    new Dictionary<string, string> { [culture] = Clip(Text(option.Label), TitleChars) })).ToArray(),
                field.Files?.MinFiles, field.Files?.MaxFiles, answer?.Value,
                answer?.Title is { } title ? Clip(title, TitleChars) : null,
                answer?.Files?.Select(name => Clip(name, FileNameChars)).ToArray());
        }).ToArray();
        return new(Text(name), questions);
    }

    // The reading with every question answered as large as it can be.
    public static StructuredConversationReading Worst(FormDefinitionResponse form, string culture) =>
        Build(form, culture, form.Draft.Fields.ToDictionary(field => field.FieldId, Largest));

    // The bytes of a reading in the envelope the engine writes.
    public static int Bytes(StructuredConversationReading reading) =>
        Encoding.UTF8.GetByteCount(FormDraftPolicy.Serialize(new { state = State, payload = reading }));

    public static int Bytes(StructuredConversationQuestion question) => Encoding.UTF8.GetByteCount(FormDraftPolicy.Serialize(question));

    private static StructuredConversationAnswer Largest(CanonicalFormField field) => field.Type switch
    {
        "shortText" or "longText" => new(new string(Widest, field.MaxLength ?? 0), null, null),
        "date" => new("9999-12-31", null, null),
        "boolean" => new("false", null, null),
        "choice" or "multiChoice" => new(Guid.Empty.ToString("D"), new string(Widest, TitleChars), null),
        "photo" or "document" => new(null, null, Enumerable.Repeat(new string(Widest, FileNameChars), field.Files?.MaxFiles ?? 0).ToArray()),
        _ => new(new string('9', NumberChars), null, null),
    };

    private static string Clip(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
}
