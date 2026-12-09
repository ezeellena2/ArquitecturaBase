using System.Globalization;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// A published version as the app loads it, in its content language, with each catalog question described for the person whose
/// data its filters use: the active one to load or correct, or a response's own to read it (VF1-A). Only reads.
/// </summary>
internal sealed class FormEntryVersionPolicy(IFormEntryReader reader, FormEntryCatalogPolicy catalogs, FormPresentationCulturePolicy presentation,
    IFormSettingsReader settings, FormIssueEntryPolicy issues)
{
    public async Task<Result<(FormEntryResponse Entry, FormVersionSchema Schema)>> DescribeAsync(Guid definitionId, Guid person,
        CancellationToken cancellationToken)
    {
        var definition = await reader.FindDefinitionAsync(definitionId, null, cancellationToken);
        if (definition is null) return FormDefinitionErrors.NotFound;
        if (definition.Deactivated) return FormEntryErrors.Unavailable;
        if (definition.Version is not { } version) return FormDefinitionErrors.NotFound;
        var schema = FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson);
        var culture = await CultureAsync(definitionId, version, schema, cancellationToken);
        FormPersonRecipientDataRow? personData = null;
        var descriptions = new Dictionary<Guid, FormEntryCatalogResponse>();
        foreach (var question in schema.Questions)
        {
            if (question.Source?.Catalog is null) continue;
            var described = await catalogs.DescribeAsync(person, question, culture, personData, cancellationToken);
            descriptions.Add(question.FieldId, described.Catalog);
            personData = described.PersonData;
        }
        return (await EntryAsync(definition, version, schema, culture, descriptions, cancellationToken), schema);
    }

    public async Task<FormEntryResponse> EntryAsync(FormEntryDefinitionRow definition, FormEntryVersionRow version, FormVersionSchema schema,
        string culture, IReadOnlyDictionary<Guid, FormEntryCatalogResponse> descriptions, CancellationToken cancellationToken,
        bool? issuePreview = null)
    {
        var definitionId = definition.DefinitionId;
        var questions = new List<FormEntryQuestionResponse>(schema.Questions.Count);
        // A published section has questions below it: its title goes on the first one.
        var sections = (schema.Sections ?? []).GroupBy(section => section.Start).ToDictionary(group => group.Key, group => group.Last().Title);
        foreach (var question in schema.Questions)
        {
            questions.Add(new(question.FieldId, question.Type, FormRecordPresentationPolicy.Text(question.Label, culture),
                Help(question, culture), question.Required, question.MaxLength,
                question.Options?.Select(option => new FormEntryChoiceResponse(option.ChoiceId, FormRecordPresentationPolicy.Text(option.Label, culture))).ToArray(),
                question.Selection, question.Files, descriptions.GetValueOrDefault(question.FieldId))
            {
                Section = sections.TryGetValue(questions.Count, out var title) ? FormRecordPresentationPolicy.Text(title, culture) : null,
                Rows = question.Rows, Repeated = question.Repeated,
                Calculation = question.Calculation, ShowWhen = question.ShowWhen,
            });
        }
        return new FormEntryResponse(definitionId, version.VersionId, version.Number, definition.Prefix,
            FormRecordPresentationPolicy.Text(FormDraftPolicy.Read<Dictionary<string, string>>(version.NameJson), culture), culture,
            FormRecordPresentationPolicy.Text(FormDraftPolicy.Read<Dictionary<string, string>>(version.SubmitLabelJson), culture),
            (await settings.FindAsync(cancellationToken)).MaxFileSizeMiB, questions)
        {
            IssuePreview = issuePreview ?? (await issues.FindAsync(definition, cancellationToken) is not null),
        };
    }

    // The (i) of a question: its own help and, after it, what each toggle of a bound question means with the value the form chose
    // (IV1-A: «Sin IVA: …» or «Con IVA: …» in «Precio unitario»).
    internal static string? Help(CanonicalFormField question, string culture)
    {
        var texts = new List<string>();
        if (question.Help is { Count: > 0 } help) texts.Add(FormRecordPresentationPolicy.Text(help, culture));
        foreach (var toggle in question.Toggles ?? [])
            if ((toggle.Value ? toggle.WhenOn : toggle.WhenOff) is { Count: > 0 } said) texts.Add(FormRecordPresentationPolicy.Text(said, culture));
        return texts.Count == 0 ? null : string.Join(" ", texts);
    }

    public (string Culture, bool IssuePreview) DescribeContext(FormResponseEntryContextRow context, FormEntryVersionRow version,
        FormVersionSchema schema)
    {
        var rules = context.CurrentRulesJson is { } json ? FormDraftPolicy.Read<FormRule[]>(json) : [];
        var requestedCulture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
        var culture = FormPresentationCulturePolicy.Culture(version, requestedCulture, schema, rules, context.CurrentPdfDesignJson);
        return (culture, issues.FromCurrentRules(context.Definition, rules) is not null);
    }

    // The menu language when the version is complete in it; the original otherwise.
    public Task<string> CultureAsync(Guid definitionId, FormEntryVersionRow version, FormVersionSchema schema, CancellationToken cancellationToken) =>
        CultureAsync(definitionId, version, schema, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, cancellationToken);

    // The same for a response loaded in the name of someone else, in their account's language (a received document passed by a reviewer).
    public Task<string> CultureAsync(Guid definitionId, FormEntryVersionRow version, FormVersionSchema schema, string culture,
        CancellationToken cancellationToken) =>
        presentation.CultureAsync(definitionId, version.Culture, culture == "en" ? "en" : "es", version.NameJson, version.SubmitLabelJson, schema,
            cancellationToken);
}
