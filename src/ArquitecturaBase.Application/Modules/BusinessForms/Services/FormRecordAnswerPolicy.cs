using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// The answers of a capture checked against its sealed version, in the order of its questions; null when one is not valid. A
/// block of rows arrives under its key as a JSON array with an object per item, <c>{"&lt;key of a question of the block&gt;":
/// "&lt;canonical value&gt;"}</c>, as «elegir varias» sends its array: between the minimum and the maximum of the block, and each
/// item answers the questions of its block as loose questions, with the same offer of a catalog for every item.
/// </summary>
internal static class FormRecordAnswerPolicy
{
    public static IReadOnlyList<FormRecordAnswer>? Normalize(FormVersionSchema schema, IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<StructuredFormCatalogOffer> offers)
    {
        var questions = schema.Questions;
        if (schema.Format != 1 || FormDraftPolicy.QuestionCount(questions) > 40 || questions.Count > 41) return null;
        // A question of the block is answered only inside its items.
        if (answers.Keys.Any(key => !questions.Any(question => question.Key == key && question.Repeated != true))) return null;
        var result = new List<FormRecordAnswer>();
        for (var index = 0; index < questions.Count; index++)
        {
            var question = questions[index];
            if (question.Type is "photo" or "document" || question.Repeated == true) continue;
            // CO1-A: a hidden question is not required and cannot bring an answer.
            if (question.ShowWhen is { } showWhen && !Shown(showWhen, result))
            {
                if (answers.TryGetValue(question.Key, out var hidden) && hidden.Length > 0) return null;
                continue;
            }
            if (question.Calculation is { } calculation)
            {
                if (answers.ContainsKey(question.Key) || !TryCalculate(question, calculation, result, offers, out var calculated)) return null;
                if (calculated is not null) result.Add(calculated);
                continue;
            }
            if (!answers.TryGetValue(question.Key, out var raw))
            {
                if (question.Required) return null;
                continue;
            }
            if (question.Type == "group")
            {
                var block = questions.Skip(index + 1).TakeWhile(child => child.Repeated == true).ToArray();
                var rows = Rows(question, block, raw, offers);
                if (rows is null) return null;
                result.Add(new(question.FieldId, question.Type, null, null, null, null, null) { Rows = rows });
                continue;
            }
            if (question.Type == "multiChoice")
            {
                var choices = MultipleChoices(question, raw, offers);
                if (choices is null) return null;
                result.Add(new(question.FieldId, question.Type, null, null, null, null, null, choices));
                continue;
            }
            // UB1-A: a point as an object; left empty, like any answer, only when it is optional.
            if (question.Type == "location")
            {
                if (raw.Length == 0)
                {
                    if (question.Required) return null;
                    continue;
                }
                if (FormLocationPolicy.Parse(raw) is not { } location) return null;
                result.Add(new(question.FieldId, question.Type, null, null, null, null, null) { Location = location });
                continue;
            }
            if (!TryScalar(question, raw, offers, out var answer)) return null;
            if (answer is not null) result.Add(answer);
        }
        return result;
    }

    /// <summary>
    /// DOC1: the first checked answer, in the order of the version's questions and of the items of the block, whose question has a
    /// fixed validation it does not pass: an account (<see cref="BankAccountKey"/>) or a CUIT or CUIL (<see cref="CuitNumber"/>);
    /// null when every one passes. The answer is kept as it was written.
    /// </summary>
    public static FormRecordAnswerFailure? FindInvalid(FormVersionSchema schema, IReadOnlyList<FormRecordAnswer> answers)
    {
        var validations = schema.Questions.Where(question => question.Validation is not null)
            .ToDictionary(question => question.FieldId, question => question.Validation!);
        if (validations.Count == 0) return null;
        foreach (var answer in answers)
        {
            if (answer.Rows is { } rows)
            {
                for (var row = 0; row < rows.Count; row++)
                    foreach (var item in rows[row])
                        if (Failure(item, validations) is { } failed) return new(failed, item.FieldId, row);
                continue;
            }
            if (Failure(answer, validations) is { } failure) return new(failure, answer.FieldId, null);
        }
        return null;
    }

    private static Error? Failure(FormRecordAnswer answer, Dictionary<Guid, string> validations) =>
        answer.Text is not { } text || !validations.TryGetValue(answer.FieldId, out var validation) ? null : ValidationFailure(validation, text);

    /// <summary>Why a text does not pass a fixed validation, or null: the one rule of every capture and of a document's proposal.</summary>
    public static Error? ValidationFailure(string validation, string text) => validation switch
    {
        FormQuestionValidation.BankAccount when BankAccountKey.Parse(text) is null => FormRecordErrors.BankAccountInvalid,
        FormQuestionValidation.TaxId when CuitNumber.Normalize(text) is null => FormRecordErrors.TaxIdInvalid,
        _ => null,
    };

    /// <summary>
    /// Whether a text has the shape of what a fixed validation checks, whether it passes or not (O44): a document's proposal leaves out
    /// as not read a text without it, which nobody could correct by copying it from the document.
    /// </summary>
    public static bool HasShape(string validation, string text) => validation switch
    {
        FormQuestionValidation.BankAccount => BankAccountKey.HasShape(text),
        FormQuestionValidation.TaxId => CuitNumber.HasShape(text),
        _ => true,
    };

    private static List<IReadOnlyList<FormRecordAnswer>>? Rows(CanonicalFormField group, IReadOnlyList<CanonicalFormField> block,
        string raw, IReadOnlyList<StructuredFormCatalogOffer> offers)
    {
        if (group.Rows is not { } limits) return null;
        try
        {
            using var json = JsonDocument.Parse(raw);
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;
            var count = json.RootElement.GetArrayLength();
            if (count < limits.MinRows || count > limits.MaxRows || count > BusinessFormRecordValue.MaxRows) return null;
            var rows = new List<IReadOnlyList<FormRecordAnswer>>(count);
            foreach (var element in json.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) return null;
                var item = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                    if (property.Value.ValueKind != JsonValueKind.String || block.All(question => question.Key != property.Name)
                        || !item.TryAdd(property.Name, property.Value.GetString()!)) return null;
                var answers = new List<FormRecordAnswer>();
                foreach (var question in block)
                {
                    if (question.Calculation is { } calculation)
                    {
                        if (item.ContainsKey(question.Key) || !TryCalculate(question, calculation, answers, offers, out var calculated)) return null;
                        if (calculated is not null) answers.Add(calculated);
                        continue;
                    }
                    if (!item.TryGetValue(question.Key, out var value))
                    {
                        if (question.Required) return null;
                        continue;
                    }
                    if (!TryScalar(question, value, offers, out var answer)) return null;
                    if (answer is not null) answers.Add(answer);
                }
                rows.Add(answers);
            }
            return rows;
        }
        catch (JsonException) { return null; }
    }

    // CO1-A: whether the earlier question a condition names has one of its answers.
    private static bool Shown(FormShowWhen showWhen, IReadOnlyList<FormRecordAnswer> known) =>
        known.FirstOrDefault(answer => answer.FieldId == showWhen.QuestionId) is { } answer && (answer.ChoiceId is { } choice
            ? showWhen.Values.Contains(choice.ToString("D"))
            : answer.Boolean is { } boolean && showWhen.Values.Contains(boolean ? "true" : "false"));

    // CA1-A: a calculation from the answers before it (those of its item, in the block), rounded to 2 decimals half-even. A product
    // or a percentage with an empty operand is left empty; a sum adds what there is, also a question of the block over all the
    // items, and is left empty without values. False only when the numbers do not fit.
    private static bool TryCalculate(CanonicalFormField question, FormCalculation calculation, IReadOnlyList<FormRecordAnswer> known,
        IReadOnlyList<StructuredFormCatalogOffer> offers, out FormRecordAnswer? answer)
    {
        answer = null;
        try
        {
            decimal? value;
            if (calculation.Operation == FormCalculation.Sum)
            {
                var values = calculation.Operands.SelectMany(operand => Values(operand, known)).ToArray();
                value = values.Length == 0 ? null : values.Sum();
            }
            else
            {
                var first = Values(calculation.Operands[0], known).Cast<decimal?>().FirstOrDefault();
                var second = Values(calculation.Operands[1], known).Cast<decimal?>().FirstOrDefault() ?? Rate(calculation.Operands[1], known, offers);
                value = first is null || second is null ? null
                    : calculation.Operation == FormCalculation.Multiply ? first * second : first * second / 100m;
            }
            if (value is { } number)
                answer = new(question.FieldId, "decimal", null, Math.Round(number, 2, MidpointRounding.ToEven), null, null, null);
            return true;
        }
        catch (OverflowException) { return false; }
    }

    // The rate a catalog option brings as its value (CA1-A): the value the offer sealed, an integer or a decimal.
    private static decimal? Rate(Guid fieldId, IReadOnlyList<FormRecordAnswer> known, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        known.FirstOrDefault(answer => answer.FieldId == fieldId)?.ChoiceId is { } choice
        && offers.FirstOrDefault(offer => offer.FieldId == fieldId)?.Options.FirstOrDefault(option => option.Id == choice)?.Value is { } value
        && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) ? rate : null;

    // The value of a question already answered, or of a question of the block in every item.
    private static IEnumerable<decimal> Values(Guid fieldId, IReadOnlyList<FormRecordAnswer> known) =>
        known.Where(answer => answer.FieldId == fieldId && answer.Decimal is not null).Select(answer => answer.Decimal!.Value)
            .Concat(known.Where(answer => answer.Rows is not null).SelectMany(answer => answer.Rows!).SelectMany(row => row)
                .Where(answer => answer.FieldId == fieldId && answer.Decimal is not null).Select(answer => answer.Decimal!.Value));

    // True with a null answer for an optional question left empty.
    private static bool TryScalar(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers,
        out FormRecordAnswer? answer)
    {
        answer = null;
        if (raw.Length == 0) return !question.Required;
        switch (question.Type)
        {
            case "shortText":
            case "longText":
                if (raw.Length > question.MaxLength || !StorableText.IsStorable(raw.AsSpan())) return false;
                answer = new(question.FieldId, question.Type, raw, null, null, null, null);
                return true;
            case "decimal":
                if (!decimal.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
                    || FormDecimalAnswerType.Canonical(raw) != FormDecimalAnswerType.Canonical(number.ToString("0.############################", CultureInfo.InvariantCulture))) return false;
                answer = new(question.FieldId, question.Type, null, number, null, null, null);
                return true;
            case "date":
                if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return false;
                answer = new(question.FieldId, question.Type, null, null, date, null, null);
                return true;
            case "boolean":
                if (!bool.TryParse(raw, out var boolean)) return false;
                answer = new(question.FieldId, question.Type, null, null, null, boolean, null);
                return true;
            case "choice":
                if (!Guid.TryParseExact(raw, "D", out var choice) || !Offered(question, choice, offers)) return false;
                answer = new(question.FieldId, question.Type, null, null, null, null, choice);
                return true;
            default: return false;
        }
    }

    private static Guid[]? MultipleChoices(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers)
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
                    || choice == Guid.Empty || !distinct.Add(choice) || !Offered(question, choice, offers)) return null;
                choices[index] = choice;
            }
            return choices;
        }
        catch (JsonException) { return null; }
    }

    // A catalog option comes from the offer of its question; an inline option, from the sealed version.
    private static bool Offered(CanonicalFormField question, Guid choice, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        question.Source?.Catalog is { } catalogId
            ? offers.SingleOrDefault(offer => offer.FieldId == question.FieldId && offer.CatalogId == catalogId)?.Options.Any(option => option.Id == choice) == true
            : question.Options?.Any(option => option.ChoiceId == choice) == true;
}

/// <summary>DOC1: the fixed validation an answer does not pass: its error, its question and, in the block, its item from 0.</summary>
internal sealed record FormRecordAnswerFailure(Error Error, Guid FieldId, int? Row);

/// <summary>A checked answer; a block keeps its items, each with its answers in the order of the questions of the block.</summary>
internal sealed record FormRecordAnswer(Guid FieldId, string Type, string? Text, decimal? Decimal, DateOnly? Date, bool? Boolean,
    Guid? ChoiceId, Guid[]? ChoiceIds = null)
{
    /// <summary>The items of a block, each with its answers; null for any other question.</summary>
    public IReadOnlyList<IReadOnlyList<FormRecordAnswer>>? Rows { get; init; }

    /// <summary>The point of a location question; null for any other question.</summary>
    public StructuredRecordLocationValue? Location { get; init; }

    // What ValuesJson keeps: a value, the array of chosen options, the point of a location or, for a block, an array per item
    // with the same shape.
    public object Value => Type switch
    {
        "shortText" or "longText" => Text!, "decimal" => Decimal!.Value, "date" => Date!.Value,
        "boolean" => Boolean!.Value, "choice" => ChoiceId!.Value, "multiChoice" => ChoiceIds!, "location" => Location!,
        "group" => Rows!.Select(row => row.Select(answer => new { answer.FieldId, answer.Value }).ToArray()).ToArray(),
        _ => throw new InvalidOperationException("Unknown form answer type."),
    };
    public override string ToString() => "FormRecordAnswer { Content = [REDACTED] }";
}
