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
        var worst = FormPublicationPolicy.CheckCultures(saved).Where(culture => culture.IsOriginal || culture.IsComplete)
            .Select(culture => FormConversationReadingPolicy.Worst(saved, culture.Culture))
            .MaxBy(FormConversationReadingPolicy.Bytes)!;
        var excess = FormConversationReadingPolicy.Bytes(worst) - MaxReadingBytes;
        var indexes = saved.Draft.Fields.Select((field, index) => (field.FieldId, index)).ToDictionary(item => item.FieldId, item => item.index);
        foreach (var question in worst.Questions.OrderByDescending(FormConversationReadingPolicy.Bytes).ThenBy(question => indexes[question.FieldId]).Take(MaxHeaviest))
        {
            if (excess <= 0) yield break;
            excess -= FormConversationReadingPolicy.Bytes(question);
            yield return indexes[question.FieldId];
        }
    }
}
