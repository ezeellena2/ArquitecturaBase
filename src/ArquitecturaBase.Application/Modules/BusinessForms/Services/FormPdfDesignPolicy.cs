using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal static class FormPdfDesignPolicy
{
    public static Result<FormPdfDesign> Normalize(FormPdfDesign? design, string originalCulture, IReadOnlyCollection<Guid> knownQuestions)
    {
        if (design is null) return Invalid("design");
        var name = Text(design.Name, originalCulture, 160, true);
        if (name is null) return Invalid("design.name." + originalCulture);
        var footer = Text(design.Footer, originalCulture, 1000, false);
        if (footer is null) return Invalid("design.footer." + originalCulture);
        if (design.QuestionIds is null || design.QuestionIds.Count > knownQuestions.Count
            || design.QuestionIds.Distinct().Count() != design.QuestionIds.Count || design.QuestionIds.Any(id => !knownQuestions.Contains(id)))
            return Invalid("design.questionIds");
        return new FormPdfDesign(name, design.QuestionIds.ToArray(), design.IncludeApproval, footer.Count == 0 ? null : footer, design.IncludePhotos);
    }
    public static IReadOnlyList<string> CompleteCultures(FormPdfDesign design, string originalCulture, FormVersionSchema schema, string formNameJson)
    {
        var formName = FormDraftPolicy.Read<Dictionary<string, string>>(formNameJson);
        // A chosen block prints its questions in its table: their texts count too.
        var withBlock = schema.Questions.Any(question => question.Type == "group" && design.QuestionIds.Contains(question.FieldId));
        var printed = schema.Questions.Where(question => design.QuestionIds.Contains(question.FieldId) || withBlock && question.Repeated == true).ToArray();
        return new[] { originalCulture, originalCulture == "es" ? "en" : "es" }
            .Where(culture => formName.TryGetValue(culture, out var formLabel) && !string.IsNullOrWhiteSpace(formLabel)
                && design.Name.TryGetValue(culture, out var name) && !string.IsNullOrWhiteSpace(name)
                && printed.All(question =>
                    !string.IsNullOrWhiteSpace(question.Label.GetValueOrDefault(culture))
                    && (question.Options ?? []).All(option => !string.IsNullOrWhiteSpace(option.Label.GetValueOrDefault(culture))))
                && (design.Footer is null || design.Footer.Count == 0
                    || design.Footer.TryGetValue(culture, out var footer) && !string.IsNullOrWhiteSpace(footer)))
            .ToArray();
    }
    public static FormPdfDesign Resolve(FormPdfDesignStoredRow? current, FormRecordStoredRow record, FormVersionSchema schema) =>
        Resolve(current, record.NameJson, schema);
    // The design chooses a block of rows whole: its questions go in its table, never apart (RG4-A).
    public static FormPdfDesign Resolve(FormPdfDesignStoredRow? current, string nameJson, FormVersionSchema schema) =>
        ResolveJson(current?.DesignJson, nameJson, schema);

    public static FormPdfDesign ResolveJson(string? designJson, string nameJson, FormVersionSchema schema) =>
        designJson is null
            ? new(FormDraftPolicy.Read<Dictionary<string,string>>(nameJson),
                schema.Questions.Where(question => question.Repeated != true).Select(question => question.FieldId).ToArray(), true, null, true)
            : FormDraftPolicy.Read<FormPdfDesign>(designJson);
    public static FormPdfDesign Default(FormRuleDefinitionRow definition) => new(FormDraftPolicy.Read<Dictionary<string,string>>(definition.NameJson),
        FormDraftPolicy.Read<FormQuestionSchema>(definition.SchemaJson).Fields.Where(field => field.Repeated != true).Select(field => field.FieldId).ToArray(), true, null, true);
    public static IReadOnlyList<Guid> KnownQuestions(FormRuleDefinitionRow definition) => FormDraftPolicy.Read<FormQuestionSchema>(definition.SchemaJson).Fields
        .Where(field => field.Repeated != true).Select(field => field.FieldId)
        .Concat(definition.HistoricalSchemas.SelectMany(row => FormDraftPolicy.Read<FormVersionSchema>(row.SchemaJson).Questions
            .Where(field => field.Repeated != true).Select(field => field.FieldId))).Distinct().ToArray();
    public static FormPdfEditorOptions EditorOptions(FormRuleDefinitionRow definition) => new(
        FormDraftPolicy.Read<Dictionary<string, string>>(definition.NameJson),
        [.. FormDraftPolicy.Read<FormQuestionSchema>(definition.SchemaJson).Fields
            .Concat(definition.HistoricalSchemas.OrderByDescending(version => version.Number)
                .SelectMany(version => FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson).Questions))
            .DistinctBy(field => field.FieldId).Where(field => field.Repeated != true)
            .Select(field => new FormPdfEditorQuestion(field.FieldId, field.Label))]);
    private static Dictionary<string,string>? Text(IReadOnlyDictionary<string,string>? text, string originalCulture, int maxLength, bool required)
    {
        if (text?.Keys.Any(culture => culture is not ("es" or "en")) == true) return null;
        var result = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var (culture, value) in text ?? new Dictionary<string,string>())
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var normalized = value.Trim();
            if (normalized.Length > maxLength || !StorableText.IsStorable(normalized)) return null;
            result.Add(culture, normalized);
        }
        return (required || result.Count > 0) && !result.ContainsKey(originalCulture) ? null : result;
    }
    private static ValidationError Invalid(string path) => FieldErrors.On(FormPdfErrors.ContentInvalid, path);
}
