using System.Text;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

// CC-D2 and regla 7 (AB-338): which saved questions are not loaded by chatting, each with its reason. A question says one reason;
// those inside a block are covered by the block. A form that filled does not fit in the reading names its heaviest questions.
internal static class FormConversationPolicy
{
    // What a capability reading may take (AiAssistantLimits.ToolResultBytes): a longer one stops the turn.
    public const int MaxReadingBytes = 16384;
    private const int MaxHeaviest = 5;
    // Worst case of a character in the JSON the engine writes (\uXXXX), and of the answers that are not text: a number, a date, a
    // boolean, a choice (its id and its title of up to 30 characters) and the name and time of a file.
    private const int CharBytes = 6, NumberBytes = 42, DateBytes = 12, BooleanBytes = 5, ChoiceBytes = 222, FileBytes = 160;

    public sealed record Problem(Guid FieldId, string Path, Error Error);

    public static IReadOnlyList<Problem> Problems(FormDefinitionResponse saved)
    {
        var fields = saved.Draft.Fields;
        var problems = new List<Problem>();
        for (var index = 0; index < fields.Count; index++)
            if (fields[index].Repeated != true && Exclusion(fields[index]) is { } error)
                problems.Add(new(fields[index].FieldId, Path(index), error));
        var excluded = problems.Select(problem => problem.FieldId).ToHashSet();
        foreach (var index in Heaviest(saved))
            if (!excluded.Contains(fields[index].FieldId))
                problems.Add(new(fields[index].FieldId, Path(index), FormConversationErrors.ReadingTooLarge));
        return problems;
    }

    private static string Path(int index) => $"draft.fields[{index}]";

    private static Error? Exclusion(CanonicalFormField field) => field.Type switch
    {
        "group" => FormConversationErrors.Rows,
        "multiChoice" => FormConversationErrors.MultipleChoice,
        "location" => FormConversationErrors.Location,
        "photo" when field.Files?.PhotoSource == "camera" => FormConversationErrors.CameraOnly,
        _ when field.Source?.GroupBy is not null => FormConversationErrors.ChooseFirst,
        _ when field.Source?.Match?.Any(match => match.QuestionId is not null) == true => FormConversationErrors.DependentList,
        _ => null,
    };

    // The questions that push the worst reading over the limit, the widest first, in the language where it is largest.
    private static IEnumerable<int> Heaviest(FormDefinitionResponse saved)
    {
        var cultures = FormPublicationPolicy.CheckCultures(saved).Where(culture => culture.IsOriginal || culture.IsComplete)
            .Select(culture => culture.Culture).ToArray();
        var worst = cultures.Select(culture => Weigh(saved, culture)).MaxBy(weight => weight.Total);
        var excess = worst.Total - MaxReadingBytes;
        foreach (var (index, bytes) in worst.Questions.OrderByDescending(question => question.Bytes).ThenBy(question => question.Index).Take(MaxHeaviest))
        {
            if (excess <= 0) yield break;
            excess -= bytes;
            yield return index;
        }
    }

    private static (int Total, (int Index, int Bytes)[] Questions) Weigh(FormDefinitionResponse saved, string culture)
    {
        var fields = saved.Draft.Fields;
        string Text(IReadOnlyDictionary<string, string> texts) =>
            texts.TryGetValue(culture, out var text) && !string.IsNullOrWhiteSpace(text) ? text : texts[saved.Draft.Culture];
        var questions = new List<(int Index, int Bytes)>();
        var readings = new List<StructuredConversationQuestion>();
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            if (field.Repeated == true || field.Type == "group") continue;
            var reading = new StructuredConversationQuestion(field.FieldId, field.Type, Text(field.Label),
                field.Help is { } help && help.Count > 0 ? help.GetValueOrDefault(culture) ?? help.GetValueOrDefault(saved.Draft.Culture) : null,
                field.Required, field.MaxLength, field.Options?.Select(option => new StructuredFormChoice(option.ChoiceId,
                    new Dictionary<string, string> { [culture] = Text(option.Label) })).ToArray(), field.Files?.MinFiles, field.Files?.MaxFiles);
            readings.Add(reading);
            var value = field.Type switch
            {
                "shortText" or "longText" => 2 + CharBytes * (field.MaxLength ?? 0),
                "decimal" => NumberBytes,
                "date" => DateBytes,
                "boolean" => BooleanBytes,
                "choice" or "multiChoice" => ChoiceBytes,
                "photo" or "document" => 2 + FileBytes * (field.Files?.MaxFiles ?? 0),
                _ => NumberBytes,
            };
            // `,"value":` and the question as the engine writes it.
            questions.Add((index, Bytes(reading) + 9 + value));
        }
        var total = Bytes(new { state = "read", payload = new StructuredConversationReading(Text(saved.Name), []) })
            + questions.Sum(question => question.Bytes + 1);
        return (total, questions.ToArray());
    }

    private static int Bytes<T>(T value) => Encoding.UTF8.GetByteCount(FormDraftPolicy.Serialize(value));
}
