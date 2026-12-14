using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// The answers of a response checked against its sealed version, in the order of its questions. A block of rows arrives under its key
/// as a JSON array with an object per item, <c>{"&lt;key of a question of the block&gt;": "&lt;canonical value&gt;"}</c>, as «elegir
/// varias» sends its array: between the minimum and the maximum of the block, and each item answers the questions of its block as loose
/// questions, with the same offer of a catalog for every item. The same code serves two modes (ADR 0037): a capture needs everything
/// required and rejects what is invalid; a proposal takes a partial answer and reports what it leaves out. What each type does with a
/// value is its handler's (<see cref="FormAnswerTypeIndex"/>).
/// </summary>
internal static class FormRecordAnswerPolicy
{
    /// <summary>The capture: the answers, or null when something is missing or invalid. Fixed validations are <see cref="FindInvalid"/>'s.</summary>
    public static IReadOnlyList<FormRecordAnswer>? Normalize(FormVersionSchema schema, IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<StructuredFormCatalogOffer> offers)
    {
        var (result, problems) = Read(schema, answers, offers, FormAnswerCheckMode.Capture);
        return problems.Count == 0 ? result : null;
    }

    /// <summary>
    /// The answers that could be read and every problem, fixed validations included, once each and in the order of the version's
    /// questions and, in the block, of its items. A capture keeps an answer that fails a fixed
    /// validation, as it was written; a proposal leaves it out.
    /// </summary>
    public static FormRecordAnswerCheck Check(FormVersionSchema schema, IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<StructuredFormCatalogOffer> offers, FormAnswerCheckMode mode)
    {
        var (result, problems) = Read(schema, answers, offers, mode);
        var failed = FixedFailures(schema, result).ToArray();
        problems.AddRange(failed);
        return new(mode == FormAnswerCheckMode.Proposal && failed.Length > 0 ? Without(result, failed) : result,
            InVersionOrder(schema.Questions, problems.Distinct()));
    }

    // A problem of no question goes first; a problem of the block, before those of its items, which go item by item.
    private static List<FormRecordAnswerFailure> InVersionOrder(IReadOnlyList<CanonicalFormField> questions,
        IEnumerable<FormRecordAnswerFailure> problems)
    {
        var places = new Dictionary<Guid, (int Block, int Question)>();
        var group = 0;
        for (var index = 0; index < questions.Count; index++)
        {
            var question = questions[index];
            if (question.Type == "group") group = index;
            places.TryAdd(question.FieldId, (question.Repeated == true ? group : index, index));
        }
        return problems.Select(problem => (Problem: problem, Place: places.GetValueOrDefault(problem.FieldId, (Block: -1, Question: -1))))
            .OrderBy(item => item.Place.Block).ThenBy(item => item.Problem.Row ?? -1).ThenBy(item => item.Place.Question)
            .Select(item => item.Problem).ToList();
    }

    /// <summary>The block that came with more items than it takes, or null.</summary>
    public static Guid? FindOversizedBlock(FormVersionSchema schema, IReadOnlyDictionary<string, string> answers)
    {
        foreach (var group in schema.Questions.Where(question => question.Rows is not null))
        {
            if (!answers.TryGetValue(group.Key, out var raw)) continue;
            try
            {
                using var json = JsonDocument.Parse(raw);
                if (json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > Maximum(group.Rows!))
                    return group.FieldId;
            }
            catch (JsonException)
            {
                // Not a block at all: the capture rejects it.
            }
        }
        return null;
    }

    private static int Maximum(FormRowSettings limits) => Math.Min(limits.MaxRows, BusinessFormRecordValue.MaxRows);

    /// <summary>
    /// DOC1: the first checked answer, in the order of the version's questions and of the items of the block, whose question has a
    /// fixed validation it does not pass: an account (<see cref="BankAccountKey"/>) or a CUIT or CUIL (<see cref="CuitNumber"/>);
    /// null when every one passes. The answer is kept as it was written.
    /// </summary>
    public static FormRecordAnswerFailure? FindInvalid(FormVersionSchema schema, IReadOnlyList<FormRecordAnswer> answers) =>
        FixedFailures(schema, answers).FirstOrDefault();

    private static IEnumerable<FormRecordAnswerFailure> FixedFailures(FormVersionSchema schema, IReadOnlyList<FormRecordAnswer> answers)
    {
        var validations = schema.Questions.Where(question => question.Validation is not null)
            .ToDictionary(question => question.FieldId, question => question.Validation!);
        if (validations.Count == 0) yield break;
        foreach (var answer in answers)
        {
            if (answer.Rows is { } rows)
            {
                for (var row = 0; row < rows.Count; row++)
                    foreach (var item in rows[row])
                        if (Failure(item, validations) is { } failed) yield return new(failed, item.FieldId, row);
                continue;
            }
            if (Failure(answer, validations) is { } failure) yield return new(failure, answer.FieldId, null);
        }
    }

    private static List<FormRecordAnswer> Without(List<FormRecordAnswer> answers, FormRecordAnswerFailure[] failed)
    {
        bool Failed(Guid fieldId, int? row) => failed.Any(failure => failure.FieldId == fieldId && failure.Row == row);
        return answers.Where(answer => answer.Rows is not null || !Failed(answer.FieldId, null))
            .Select(answer => answer.Rows is not { } rows ? answer : answer with
            {
                Rows = rows.Select((row, index) => (IReadOnlyList<FormRecordAnswer>)row.Where(item => !Failed(item.FieldId, index)).ToList()).ToList(),
            }).ToList();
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

    private static (List<FormRecordAnswer> Answers, List<FormRecordAnswerFailure> Problems) Read(FormVersionSchema schema,
        IReadOnlyDictionary<string, string> answers, IReadOnlyList<StructuredFormCatalogOffer> offers, FormAnswerCheckMode mode)
    {
        var questions = schema.Questions;
        var result = new List<FormRecordAnswer>();
        var problems = new List<FormRecordAnswerFailure>();
        // A problem of no question, such as an unknown key or a version that cannot be read, has no field.
        if (schema.Format != 1 || FormDraftPolicy.QuestionCount(questions) > 40 || questions.Count > 41)
        {
            problems.Add(Invalid(Guid.Empty));
            return (result, problems);
        }
        // A question of the block is answered only inside its items.
        foreach (var key in answers.Keys.Where(key => !questions.Any(question => question.Key == key && question.Repeated != true)))
            problems.Add(Invalid(questions.FirstOrDefault(question => question.Key == key)?.FieldId ?? Guid.Empty));
        for (var index = 0; index < questions.Count; index++)
        {
            var question = questions[index];
            if (question.Type is "photo" or "document" || question.Repeated == true) continue;
            // CO1-A: a hidden question is not required and cannot bring an answer.
            if (question.ShowWhen is { } showWhen && !Shown(showWhen, result))
            {
                if (answers.TryGetValue(question.Key, out var hidden) && hidden.Length > 0) problems.Add(Invalid(question.FieldId));
                continue;
            }
            if (question.Type == "group" && answers.TryGetValue(question.Key, out var items))
            {
                var block = questions.Skip(index + 1).TakeWhile(child => child.Repeated == true).ToArray();
                if (Rows(question, block, items, offers, mode, problems) is { } rows)
                    result.Add(new(question.FieldId, question.Type, null, null, null, null, null) { Rows = rows });
                continue;
            }
            Answer(question, answers, offers, mode, null, result, problems);
        }
        return (result, problems);
    }

    // One question outside a block or of one item, after the answers before it: its calculation or its value, read by the handler of its type.
    private static void Answer(CanonicalFormField question, IReadOnlyDictionary<string, string> answers,
        IReadOnlyList<StructuredFormCatalogOffer> offers, FormAnswerCheckMode mode, int? row, List<FormRecordAnswer> result,
        List<FormRecordAnswerFailure> problems)
    {
        if (question.Calculation is { } calculation)
        {
            if (answers.ContainsKey(question.Key)) problems.Add(Invalid(question.FieldId, row));
            if (!TryCalculate(question, calculation, result, offers, out var calculated)) problems.Add(Invalid(question.FieldId, row));
            else if (calculated is not null) result.Add(calculated);
            return;
        }
        var missing = !answers.TryGetValue(question.Key, out var raw);
        // An optional question may come empty; «elegir varias» sends an array even when it chooses nothing.
        if (missing || raw!.Length == 0 && question.Type != "multiChoice")
        {
            if (question.Required && mode == FormAnswerCheckMode.Capture) problems.Add(Invalid(question.FieldId, row));
            return;
        }
        if (FormAnswerTypeIndex.Find(question.Type)?.Answer(question, raw, offers) is { IsSuccess: true } answer) result.Add(answer.Value);
        else problems.Add(Invalid(question.FieldId, row));
    }

    // The items of a block; null when the block itself cannot be read. A proposal keeps the first ones when there are too many and
    // accepts fewer than the minimum.
    private static List<IReadOnlyList<FormRecordAnswer>>? Rows(CanonicalFormField group, IReadOnlyList<CanonicalFormField> block,
        string raw, IReadOnlyList<StructuredFormCatalogOffer> offers, FormAnswerCheckMode mode, List<FormRecordAnswerFailure> problems)
    {
        try
        {
            using var json = JsonDocument.Parse(raw);
            if (group.Rows is not { } limits || json.RootElement.ValueKind != JsonValueKind.Array)
            {
                problems.Add(Invalid(group.FieldId));
                return null;
            }
            var count = json.RootElement.GetArrayLength();
            var maximum = Maximum(limits);
            if (count > maximum || count < limits.MinRows && mode == FormAnswerCheckMode.Capture)
            {
                problems.Add(Invalid(group.FieldId));
                if (mode == FormAnswerCheckMode.Capture) return null;
                count = Math.Min(count, maximum);
            }
            var rows = new List<IReadOnlyList<FormRecordAnswer>>(count);
            foreach (var element in json.RootElement.EnumerateArray().Take(count))
            {
                var answers = new List<FormRecordAnswer>();
                if (Item(element, group, block, rows.Count, problems) is { } item)
                    foreach (var question in block)
                        Answer(question, item, offers, mode, rows.Count, answers, problems);
                rows.Add(answers);
            }
            return rows;
        }
        catch (JsonException)
        {
            problems.Add(Invalid(group.FieldId));
            return null;
        }
    }

    // The values of an item by the key of its question; null when the item is not an object.
    private static Dictionary<string, string>? Item(JsonElement element, CanonicalFormField group, IReadOnlyList<CanonicalFormField> block,
        int row, List<FormRecordAnswerFailure> problems)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            problems.Add(Invalid(group.FieldId, row));
            return null;
        }
        var item = new Dictionary<string, string>(StringComparer.Ordinal);
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var question = block.FirstOrDefault(question => question.Key == property.Name);
            if (question is null) problems.Add(Invalid(group.FieldId, row));
            // A question written twice has no value to take: neither the first nor the next one.
            else if (!written.Add(property.Name) || property.Value.ValueKind != JsonValueKind.String)
            {
                item.Remove(property.Name);
                problems.Add(Invalid(question.FieldId, row));
            }
            else item[property.Name] = property.Value.GetString()!;
        }
        return item;
    }

    private static FormRecordAnswerFailure Invalid(Guid fieldId, int? row = null) => new(FormRecordErrors.InvalidResponse, fieldId, row);

    // CO1-A: whether the earlier question a condition names has one of its answers.
    internal static bool Shown(FormShowWhen showWhen, IReadOnlyList<FormRecordAnswer> known) =>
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
}

/// <summary>Whether the answers are a whole response or what someone proposes so far.</summary>
internal enum FormAnswerCheckMode { Capture, Proposal }

internal sealed record FormRecordAnswerCheck(IReadOnlyList<FormRecordAnswer> Answers, IReadOnlyList<FormRecordAnswerFailure> Problems);

/// <summary>A problem of an answer: its error, its question and, in the block, its item from 0.</summary>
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
