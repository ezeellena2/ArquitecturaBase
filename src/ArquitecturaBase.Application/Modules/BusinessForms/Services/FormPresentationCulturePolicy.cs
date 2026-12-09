using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormPresentationCulturePolicy(IFormRuleReader rules, IFormPdfDesignReader pdfDesigns)
{
    public async Task<StructuredFormPreparationResponse> PrepareAsync(Guid definitionId, string originalCulture,
        string requestedCulture, string nameJson, string submitLabelJson, FormVersionSchema schema,
        StructuredFormPreparationResponse prepared, CancellationToken ct)
    {
        var culture = await CultureAsync(definitionId, originalCulture, requestedCulture, nameJson, submitLabelJson, schema, ct);
        return Localize(prepared, schema, originalCulture, culture);
    }

    public static StructuredFormPreparationResponse Prepare(FormAssistantCandidateRow row, FormAssistantPresentationRow source,
        string requestedCulture, FormVersionSchema schema, StructuredFormPreparationResponse prepared)
    {
        var version = new FormEntryVersionRow(row.VersionId, row.VersionNumber, row.NameJson, row.SubmitLabelJson, row.Culture, row.SchemaJson);
        var currentRules = source.RulesJson is { } json ? FormDraftPolicy.Read<FormRule[]>(json) : [];
        return Localize(prepared, schema, row.Culture, Culture(version, requestedCulture, schema, currentRules, source.PdfDesignJson));
    }

    private static StructuredFormPreparationResponse Localize(StructuredFormPreparationResponse prepared, FormVersionSchema schema,
        string originalCulture, string culture)
    {
        var unavailable = prepared.Catalogs.Where(catalog => !CatalogComplete(catalog)).ToArray();
        if (unavailable.Length > 0)
            return new([], unavailable.Select(catalog => new StructuredFormPreparationIssue(catalog.FieldId,
                schema.Questions.Single(question => question.FieldId == catalog.FieldId).Label[originalCulture],
                FormRecordErrors.CatalogUnavailable.Code)).ToArray()) { Culture = originalCulture };
        var catalogs = prepared.Catalogs.Select(catalog => catalog with
        {
            Label = schema.Questions.Single(question => question.FieldId == catalog.FieldId).Label[culture],
            CatalogName = FormRecordPresentationPolicy.Text(catalog.CatalogNames!, culture),
            Options = catalog.Options.Select(option => Localize(option, culture)).ToArray(),
        }).ToArray();
        return prepared with { Culture = culture, Catalogs = catalogs };
    }

    /// <summary>
    /// The requested culture when the form, its current rules' messages and PDF design are complete in it; otherwise the
    /// form's original. The capture keeps it, so notices and the PDF follow it.
    /// </summary>
    public async Task<string> CultureAsync(Guid definitionId, string originalCulture, string requestedCulture, string nameJson,
        string submitLabelJson, FormVersionSchema schema, CancellationToken ct)
    {
        var ruleSet = await rules.FindCurrentAsync(definitionId, ct);
        var revisionRules = ruleSet is null ? [] : FormDraftPolicy.Read<FormRule[]>(ruleSet.RulesJson);
        var (complete, _) = await CompleteAsync(definitionId, originalCulture, nameJson, schema, revisionRules, ct);
        return ChooseCulture(originalCulture, requestedCulture, submitLabelJson, complete);
    }

    public static string Culture(FormEntryVersionRow version, string requestedCulture, FormVersionSchema schema,
        IReadOnlyList<FormRule> currentRules, string? currentPdfDesignJson)
    {
        var design = GeneratesPdf(currentRules) ? FormPdfDesignPolicy.ResolveJson(currentPdfDesignJson, version.NameJson, schema) : null;
        var complete = Complete(version.Culture, version.NameJson, schema, currentRules, design);
        return ChooseCulture(version.Culture, requestedCulture, version.SubmitLabelJson, complete);
    }

    public async Task<IReadOnlyList<string>> CompleteForRecordAsync(FormActionRecordRow snapshot,
        IReadOnlyList<FormRule> revisionRules, FormVersionSchema ruleQuestions, CancellationToken ct)
    {
        var captured = snapshot.Response.Record;
        var schema = FormDraftPolicy.Read<FormVersionSchema>(captured.SchemaJson);
        var (complete, design) = await CompleteAsync(captured.DefinitionId, snapshot.OriginalCulture, captured.NameJson, schema, revisionRules, ct);
        var used = FormActionMessagePolicy.UsedFields(revisionRules, ruleQuestions);
        if (design is not null)
            used.UnionWith(schema.Questions.Where(question => design.QuestionIds.Contains(question.FieldId)).Select(question => question.FieldId));
        return complete.Intersect(FormRecordReferencePolicy.CompleteCultures(snapshot, used)).ToArray();
    }

    private async Task<(IReadOnlyList<string> Cultures, FormPdfDesign? Pdf)> CompleteAsync(Guid definitionId, string originalCulture, string nameJson,
        FormVersionSchema schema, IReadOnlyList<FormRule> revisionRules, CancellationToken ct)
    {
        var design = GeneratesPdf(revisionRules)
            ? FormPdfDesignPolicy.Resolve(await pdfDesigns.FindCurrentAsync(definitionId, ct), nameJson, schema) : null;
        return (Complete(originalCulture, nameJson, schema, revisionRules, design), design);
    }

    private static string ChooseCulture(string originalCulture, string requestedCulture, string submitLabelJson,
        IReadOnlyList<string> complete)
    {
        var submit = FormDraftPolicy.Read<Dictionary<string, string>>(submitLabelJson);
        return complete.Contains(requestedCulture) && Has(submit, requestedCulture) ? requestedCulture : originalCulture;
    }

    private static bool GeneratesPdf(IReadOnlyList<FormRule> revisionRules) =>
        revisionRules.SelectMany(rule => rule.Actions).Any(action => action.Kind == "GeneratePdf");

    private static string[] Complete(string originalCulture, string nameJson, FormVersionSchema schema,
        IReadOnlyList<FormRule> revisionRules, FormPdfDesign? design)
    {
        var name = FormDraftPolicy.Read<Dictionary<string, string>>(nameJson);
        var complete = FormActionMessagePolicy.CompleteCultures(revisionRules, originalCulture)
            .Where(culture => Has(name, culture) && schema.Questions.All(question => Has(question.Label, culture)
                && (question.Help is null || !Has(question.Help, originalCulture) || Has(question.Help, culture))
                && (question.Options?.All(option => Has(option.Label, culture)) ?? true))).ToArray();
        return design is null ? complete
            : complete.Intersect(FormPdfDesignPolicy.CompleteCultures(design, originalCulture, schema, nameJson)).ToArray();
    }

    // A catalog keeps its own original language: its name, texts and details show in the form's culture and, without a
    // translation, in the catalog's original, so any text will do and the form keeps its culture.
    private static bool CatalogComplete(StructuredFormCatalogOffer catalog) =>
        catalog.CatalogNames is { } names && names.Values.Any(name => !string.IsNullOrWhiteSpace(name))
        && catalog.Options.All(option => option.Translations is { } translations
            && translations.Values.Any(text => !string.IsNullOrWhiteSpace(text.Text)));
    private static StructuredFormCatalogOption Localize(StructuredFormCatalogOption option, string culture)
    {
        var translations = option.Translations!;
        var text = translations.GetValueOrDefault(culture);
        var original = translations.GetValueOrDefault(culture == "en" ? "es" : "en") ?? text!;
        return option with
        {
            Text = !string.IsNullOrWhiteSpace(text?.Text) ? text.Text : original.Text,
            Detail = !string.IsNullOrWhiteSpace(text?.Detail) ? text.Detail : original.Detail
        };
    }
    private static bool Has(IReadOnlyDictionary<string, string> texts, string culture) =>
        texts.TryGetValue(culture, out var value) && !string.IsNullOrWhiteSpace(value);
}
