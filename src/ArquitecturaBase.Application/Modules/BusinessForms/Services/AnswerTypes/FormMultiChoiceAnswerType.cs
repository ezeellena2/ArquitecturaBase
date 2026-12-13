using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormMultiChoiceAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.MultiChoice;
    public override string Type => "multiChoice";

    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        Choices(question, raw, offers) is { } choices
            ? new FormRecordAnswer(question.FieldId, Type, null, null, null, null, null, choices) : FormRecordErrors.InvalidResponse;

    // A JSON array of different offered options, between the minimum and the maximum of the question.
    private static Guid[]? Choices(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers)
    {
        if (question.Selection is not { } range || range.MinSelected < 0 || range.MaxSelected is < 1 or > 20
            || range.MinSelected > range.MaxSelected || question.Required != (range.MinSelected > 0)) return null;
        try
        {
            using var json = JsonDocument.Parse(raw);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;
            var count = json.RootElement.GetArrayLength();
            if (count < range.MinSelected || count > range.MaxSelected) return null;
            var choices = new Guid[count];
            var distinct = new HashSet<Guid>();
            for (var index = 0; index < count; index++)
            {
                var value = json.RootElement[index];
                if (value.ValueKind != JsonValueKind.String || !Guid.TryParseExact(value.GetString(), "D", out var choice)
                    || choice == Guid.Empty || !distinct.Add(choice) || !FormChoiceAnswerType.Offered(question, choice, offers)) return null;
                choices[index] = choice;
            }
            return choices;
        }
        catch (JsonException) { return null; }
    }
}
