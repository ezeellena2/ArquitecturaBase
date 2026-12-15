using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormCatalogOptionsPolicy(IFormCatalogReader catalogs, IFormCatalogFilterReader filters, IFormPersonDataReader people)
{
    private static readonly string[] Cultures = ["es", "en"];

    /// <summary>How many options of each list the official preview offers (VO1-A).</summary>
    public const int PreviewOptionLimit = 20;

    public async Task<StructuredFormPreparationResponse> PrepareAsync(Guid recipient, string culture,
        FormVersionSchema schema, string? originalCulture, CancellationToken ct, bool inspectOnly = false,
        FormPersonRecipientDataRow? recipientData = null, FormAssistantCatalogBatch? batch = null, bool allowLargeCatalogs = false)
    {
        var questions = schema.Questions.Where(question => question.Source?.Catalog is not null).ToArray();
        var offers = new List<StructuredFormCatalogOffer>();
        var issues = new List<StructuredFormPreparationIssue>();
        var personData = batch?.PersonData ?? recipientData;
        foreach (var question in questions)
        {
            var label = FormRecordPresentationPolicy.Text(question.Label, culture);
            var source = batch is null
                ? await ResolveAsync(recipient, question, personData, ct)
                : await ResolveAsync(recipient, question, batch.Catalogs.GetValueOrDefault(question.Source!.Catalog!.Value), personData, ct);
            personData = source.PersonData;
            if (source.Issue is { } code)
            {
                issues.Add(new(question.FieldId, label, code, MissingData: source.MissingData));
                continue;
            }
            var catalog = source.Catalog!;
            var valueType = ValueType(catalog);
            // A question that chooses by a field gets the corresponding grouping only while its field is active.
            var hasItems = FormCatalogKindPolicy.HasItems(catalog.Kind);
            var groupBy = hasItems ? GroupByField(question, source.Fields) : null;
            if (hasItems && question.Source!.GroupBy is not null && groupBy is null)
            {
                issues.Add(new(question.FieldId, label, FormRecordErrors.CatalogFilterUnavailable.Code));
                continue;
            }
            var (options, grouping, exceedsLimit) = await ReadOfferAsync(source, recipient, culture, groupBy, batch, ct);
            var largeConversed = allowLargeCatalogs && question.Selection is null && groupBy is null && (exceedsLimit || options.Count > 200);
            if (exceedsLimit && !largeConversed)
            {
                issues.Add(new(question.FieldId, label, question.Selection is null
                    ? FormRecordErrors.CatalogTooLarge.Code : FormRecordErrors.CatalogTooLargeForMultiple.Code));
                continue;
            }
            var rawOffer = new StructuredFormCatalogOffer(question.FieldId, question.Key, label, catalog.Id, catalog.Revision, catalog.Kind,
                Name(catalog.NameJson, culture, originalCulture), options,
                FormDraftPolicy.Read<Dictionary<string, string>>(catalog.NameJson), valueType, grouping);
            var invalidValues = FormCatalogOfferPolicy.InvalidValues(rawOffer)
                || !inspectOnly && largeConversed && (options.Any(FormCatalogOfferPolicy.IsInvalid)
                    || options.Select(option => option.Id).Distinct().Count() != options.Count);
            var offer = largeConversed && !invalidValues
                ? rawOffer with { Options = inspectOnly ? rawOffer.Options : [], ExceedsOfferLimit = true }
                : rawOffer;
            var issue = invalidValues ? FormRecordErrors.CatalogOptionInvalid.Code
                : inspectOnly || offer.ExceedsOfferLimit ? null
                : FormCatalogOfferPolicy.Validate(question.Required, offer.Options, question.Selection, grouping);
            if (issue is not null) issues.Add(new(question.FieldId, label, issue, offer.CatalogName,
                issue == FormRecordErrors.CatalogOptionInvalid.Code ? options.Count(option => FormCatalogOfferPolicy.IsInvalid(option)
                    || FormCatalogOfferPolicy.InvalidValue(option, valueType)) : null));
            else offers.Add(offer);
        }
        return new(offers, issues) { Culture = culture };
    }

    internal async Task<FormAssistantCatalogBatch> PrepareBatchAsync(Guid recipient, CanonicalFormField[] questions,
        IReadOnlyList<FormCatalogSourceRow> catalogRows, CancellationToken cancellationToken)
    {
        var personData = questions.Any(question => question.Source?.Match?.Any(match => match.PersonAttributeId is not null) == true)
            ? await people.FindRecipientDataAsync(recipient, cancellationToken) : null;
        return new(catalogRows.ToDictionary(catalog => catalog.Id), personData);
    }

    private async Task<FormAssistantCatalogOffer> ReadOfferAsync(FormCatalogQuestionSource source, Guid recipient, string culture,
        BusinessFormCatalogField? groupBy, FormAssistantCatalogBatch? batch, CancellationToken ct)
    {
        if (batch is null) return await ReadOfferAsync(source, recipient, culture, groupBy, ct);
        var key = new FormAssistantCatalogOfferKey(source.Catalog!.Id, source.Containment, culture, groupBy?.Id,
            source.Presentation is { } presentation ? FormDraftPolicy.Serialize(presentation) : null);
        if (batch.Offers.TryGetValue(key, out var existing)) return existing;
        var offer = await ReadOfferAsync(source, recipient, culture, groupBy, ct);
        batch.Offers.Add(key, offer);
        return offer;
    }

    private async Task<FormAssistantCatalogOffer> ReadOfferAsync(FormCatalogQuestionSource source, Guid recipient, string culture,
        BusinessFormCatalogField? groupBy, CancellationToken ct)
    {
        var catalog = source.Catalog!;
        if (!FormCatalogKindPolicy.HasItems(catalog.Kind))
        {
            var definition = FormDraftPolicy.Read<FormCatalogFilterDefinition>(catalog.FiltersJson!);
            var preview = await filters.FindPreviewAsync(recipient, definition, ct);
            return new(preview.ExceedsLimit ? [] : FilterOptions(preview.Items, definition, culture), null, preview.ExceedsLimit);
        }
        var items = await catalogs.ListOfferItemsAsync(catalog.Id, ct, source.Containment, groupBy is null ? OfferReadLimit : BusinessFormCatalog.MaxItems);
        var options = await ManualOptionsAsync(source, items, culture, ct);
        if (groupBy is null) return new(options, null, false);
        var (grouped, grouping) = await GroupAsync(groupBy, items, options, culture, ct);
        return new(grouped, grouping, false);
    }
    /// <summary>
    /// VO1-A (2026-11-06): sample options for the official preview of a published version, so it can be gone through like on the
    /// phone: the first <see cref="PreviewOptionLimit"/> options of each catalog question, in order, with their shown texts in
    /// <paramref name="culture"/>. The preview is for nobody in particular: without person filters or filters by another answer,
    /// while fixed filters still apply; a people list is the one <paramref name="viewer"/> would get. A catalog that cannot be
    /// offered is left out, so its list stays empty.
    /// </summary>
    public async Task<IReadOnlyList<StructuredFormCatalogOffer>> PreviewAsync(Guid viewer, string culture, FormVersionSchema schema,
        string? originalCulture, CancellationToken ct)
    {
        var offers = new List<StructuredFormCatalogOffer>();
        foreach (var question in schema.Questions.Where(question => question.Source?.Catalog is not null))
        {
            if (await catalogs.FindAsync(question.Source!.Catalog!.Value, ct) is not { IsActive: true } stored) continue;
            var catalog = FormCatalogSourceRow.From(stored);
            IReadOnlyList<StructuredFormCatalogOption> options;
            if (FormCatalogKindPolicy.HasItems(catalog.Kind))
            {
                var fields = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson);
                var containment = FormCatalogMatchPolicy.FixedContainment(question.Source.Match, fields);
                var presentation = question.Source.Presentation ?? (catalog.PresentationJson is null ? null
                    : FormDraftPolicy.Read<FormCatalogPresentation>(catalog.PresentationJson));
                if (containment.IsFailure || !FormCatalogPresentationPolicy.ValidConfiguration(presentation, fields, catalog.ValueType)) continue;
                var source = new FormCatalogQuestionSource(catalog, fields, presentation, containment.Value, null, null, null);
                var groupBy = GroupByField(question, fields);
                if (question.Source.GroupBy is not null && groupBy is null) continue;
                var items = await catalogs.ListOfferItemsAsync(catalog.Id, ct, containment.Value, groupBy is null ? PreviewOptionLimit : BusinessFormCatalog.MaxItems);
                options = await ManualOptionsAsync(source, items, culture, ct);
                if (groupBy is not null)
                {
                    // LD2-A: the first values, each with its first options.
                    var (grouped, grouping) = await GroupAsync(groupBy, items, options, culture, ct);
                    var shown = grouping.Groups.Take(PreviewOptionLimit).ToArray();
                    var kept = shown.SelectMany(group => grouped.Where(option => option.Group == group.Value).Take(PreviewOptionLimit)).Select(option => option.Id).ToHashSet();
                    offers.Add(new(question.FieldId, question.Key, FormRecordPresentationPolicy.Text(question.Label, culture), catalog.Id, catalog.Revision,
                        catalog.Kind, Name(catalog.NameJson, culture, originalCulture), grouped.Where(option => kept.Contains(option.Id)).ToArray(),
                        FormDraftPolicy.Read<Dictionary<string, string>>(catalog.NameJson), ValueType(catalog), grouping with { Groups = shown }));
                    continue;
                }
            }
            else
            {
                if (question.Source.Match is { Count: > 0 } || question.Source.Presentation is not null) continue;
                var definition = FormDraftPolicy.Read<FormCatalogFilterDefinition>(catalog.FiltersJson!);
                options = FilterOptions((await filters.FindPreviewAsync(viewer, definition, ct)).Items, definition, culture);
            }
            offers.Add(new(question.FieldId, question.Key, FormRecordPresentationPolicy.Text(question.Label, culture), catalog.Id, catalog.Revision,
                catalog.Kind, Name(catalog.NameJson, culture, originalCulture), options.Take(PreviewOptionLimit).ToArray(),
                FormDraftPolicy.Read<Dictionary<string, string>>(catalog.NameJson), ValueType(catalog)));
        }
        return offers;
    }

    public static StructuredFormPreparationResponse ValidatePrepared(StructuredFormPreparationResponse prepared, FormVersionSchema schema,
        bool allowLargeCatalogs = false)
    {
        if (!prepared.CanSend) return prepared;
        var questions = schema.Questions.ToDictionary(question => question.FieldId);
        var offers = new List<StructuredFormCatalogOffer>();
        var issues = new List<StructuredFormPreparationIssue>();
        foreach (var offer in prepared.Catalogs)
        {
            var question = questions[offer.FieldId];
            var largeValid = allowLargeCatalogs && offer.ExceedsOfferLimit && question.Selection is null && offer.Grouping is null;
            var code = FormCatalogOfferPolicy.InvalidValues(offer)
                || largeValid && (offer.Options.Any(FormCatalogOfferPolicy.IsInvalid)
                    || offer.Options.Select(option => option.Id).Distinct().Count() != offer.Options.Count)
                ? FormRecordErrors.CatalogOptionInvalid.Code
                : largeValid ? null
                : FormCatalogOfferPolicy.Validate(question.Required, offer.Options, question.Selection, offer.Grouping);
            if (code is null) offers.Add(largeValid && offer.Options.Count > 0 ? offer with { Options = [] } : offer);
            else issues.Add(new(offer.FieldId, offer.Label, code, offer.CatalogName,
                code == FormRecordErrors.CatalogOptionInvalid.Code ? offer.Options.Count(option => FormCatalogOfferPolicy.IsInvalid(option)
                    || FormCatalogOfferPolicy.InvalidValue(option, offer.ValueType)) : null));
        }
        return prepared with { Catalogs = offers, Issues = issues };
    }

    /// <summary>
    /// The catalog of a question with its fields, presentation and the containment of its fixed and person filters for
    /// <paramref name="recipient"/>, or the issue that blocks it. Person data are read once and travel in the result. A filter by
    /// another answer takes it from <paramref name="answers"/>; without it the question is blocked (a channel cannot ask it).
    /// </summary>
    public async Task<FormCatalogQuestionSource> ResolveAsync(Guid recipient, CanonicalFormField question,
        FormPersonRecipientDataRow? personData, CancellationToken ct, IReadOnlyDictionary<Guid, Guid>? answers = null)
    {
        var catalog = await catalogs.FindAsync(question.Source!.Catalog!.Value, ct);
        return await ResolveAsync(recipient, question, catalog is null ? null : FormCatalogSourceRow.From(catalog), personData, ct, answers);
    }

    public async Task<FormCatalogQuestionSource> ResolveAsync(Guid recipient, CanonicalFormField question, FormCatalogSourceRow? catalog,
        FormPersonRecipientDataRow? personData, CancellationToken ct, IReadOnlyDictionary<Guid, Guid>? answers = null,
        FormEntryRecipientFilterData? recipientFilters = null)
    {
        if (catalog is not { IsActive: true }) return FormCatalogQuestionSource.Blocked(FormRecordErrors.CatalogUnavailable.Code, personData);
        var questionSource = question.Source!;
        if (catalog.Kind != "Manual" && (questionSource.Match is { Count: > 0 } || questionSource.Presentation is not null))
            return FormCatalogQuestionSource.Blocked(FormRecordErrors.CatalogFilterUnavailable.Code, personData);
        var fields = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson);
        if (recipientFilters is null && questionSource.Match?.Any(match => match.PersonAttributeId is not null) == true)
            personData ??= await people.FindRecipientDataAsync(recipient, ct);
        var personValues = recipientFilters?.Values ?? (personData is null ? null : FormCatalogMatchPolicy.RecipientValues(personData));
        var attributes = recipientFilters?.Attributes ?? personData?.Attributes ?? [];
        var containment = FormCatalogMatchPolicy.Containment(questionSource.Match, fields, attributes, personValues, answers);
        if (containment.IsFailure)
            return FormCatalogQuestionSource.Blocked(containment.Error.Code, personData, containment.Error.Code == FormRecordErrors.RecipientDataMissing.Code
                ? MissingData(attributes, FormCatalogMatchPolicy.MissingPersonAttribute(questionSource.Match, personValues)!.Value) : null);
        var presentation = questionSource.Presentation ?? (catalog.PresentationJson is null ? null
            : FormDraftPolicy.Read<FormCatalogPresentation>(catalog.PresentationJson));
        if (!FormCatalogPresentationPolicy.ValidConfiguration(presentation, fields, catalog.ValueType))
            return FormCatalogQuestionSource.Blocked(FormRecordErrors.CatalogFilterUnavailable.Code, personData);
        return new(catalog, fields, presentation, containment.Value, personData, null, null);
    }

    /// <summary>The active items as offered options, in order, with their texts, value and shown title and description in <paramref name="culture"/>.</summary>
    public async Task<IReadOnlyList<StructuredFormCatalogOption>> ManualOptionsAsync(FormCatalogQuestionSource source,
        IReadOnlyList<FormCatalogStoredItemRow> items, string culture, CancellationToken ct)
    {
        var active = items.Where(item => item.IsActive).OrderBy(item => item.Position).ThenBy(item => item.Id).ToArray();
        if (source.Presentation is null)
            return active.Select(item => ManualOption(source, item, ReadOnlyDictionary<Guid, FormCatalogItemLabelRow>.Empty, culture)).ToArray();
        var values = active.Select(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson)).ToArray();
        var sourceItems = await FormCatalogFieldPresentation.ReferencedChoicesAsync(PresentationFields(source), values, catalogs, ct);
        return active.Select((item, index) => ManualOption(source, item, sourceItems, culture, values[index])).ToArray();
    }

    internal static BusinessFormCatalogField[] PresentationFields(FormCatalogQuestionSource source) =>
        FormCatalogFieldPresentation.FieldsForPresentation(source.Presentation, source.Fields);

    internal static StructuredFormCatalogOption ManualOption(FormCatalogQuestionSource source, FormCatalogStoredItemRow item,
        IReadOnlyDictionary<Guid, FormCatalogItemLabelRow> sourceItems, string culture,
        IReadOnlyDictionary<string, JsonElement>? stored = null)
    {
        var catalog = source.Catalog!;
        var shown = source.Presentation is null ? null : FormCatalogPresentationPolicy.Compose(source.Presentation,
            FormCatalogFieldPresentation.Values(item, source.Fields, sourceItems, culture, catalog.ValueType, stored));
        return new StructuredFormCatalogOption(item.Id, item.TextFor(culture), item.DetailFor(culture), ManualTexts(item),
            ValueType(catalog) is null ? null : item.Value, shown is null ? null : new(shown.Title, shown.Description));
    }

    public static IReadOnlyList<StructuredFormCatalogOption> FilterOptions(IReadOnlyList<FormCatalogFilterOptionResponse> items,
        FormCatalogFilterDefinition definition, string culture) =>
        items.Select(item => new StructuredFormCatalogOption(item.Id,
            definition.TextColumn == "active" ? FormCatalogOfferPolicy.LocalizeBoolean(item.Text, culture) : item.Text,
            definition.DetailColumn == "active" && item.Detail is not null
                ? FormCatalogOfferPolicy.LocalizeBoolean(item.Detail, culture) : item.Detail, FilterTexts(item, definition))).ToArray();

    // Enough options to tell when a list passes its limit of 200.
    private const int OfferReadLimit = 201;

    // LD1-A: the field a question chooses first by, while it is an active field of text or catalog type.
    private static BusinessFormCatalogField? GroupByField(CanonicalFormField question, IReadOnlyList<BusinessFormCatalogField> fields) =>
        question.Source?.GroupBy is { } groupBy ? fields.SingleOrDefault(field => field.Id == groupBy && field.IsActive && field.Type is "text" or "catalog") : null;

    // LD2-A: each option with its value in the field to choose first, and the values in order with their texts, as the app lists
    // them (`FormCatalogGroupPolicy.Present`), under the field's name in the offer's culture.
    private async Task<(IReadOnlyList<StructuredFormCatalogOption> Options, StructuredFormCatalogGrouping Grouping)> GroupAsync(BusinessFormCatalogField field,
        IReadOnlyList<FormCatalogStoredItemRow> items, IReadOnlyList<StructuredFormCatalogOption> options, string culture, CancellationToken ct)
    {
        var key = field.Id.ToString("D");
        var values = items.ToDictionary(item => item.Id, item => FormCatalogGroupPolicy.Value(item.FieldValuesJson, key));
        var grouped = options.Select(option => option with { Group = values[option.Id] }).ToArray();
        var rows = grouped.GroupBy(option => option.Group).Select(group => new FormEntryGroupRow(group.Key, group.Count())).ToArray();
        var sourceItems = field.Type == "catalog" && field.SourceCatalogId is { } sourceId
            ? await catalogs.ListItemsByIdsAsync(FormCatalogGroupPolicy.SourceItemIds(rows.Select(row => row.Value)), [sourceId], ct) : [];
        var groups = FormCatalogGroupPolicy.Present(field, rows, sourceItems, culture).Select(group => new StructuredFormCatalogGroup(group.Id, group.Text)).ToArray();
        return (grouped, new(FormRecordPresentationPolicy.Text(field.Name, culture), groups));
    }

    /// <summary>The typed value of a Manual catalog's options; a text catalog and Filters offer none.</summary>
    public static string? ValueType(FormCatalogSourceRow catalog) => FormCatalogKindPolicy.HasItems(catalog.Kind) && catalog.ValueType != "Text" ? catalog.ValueType : null;

    // The datum's name is for the operator, so it follows the menu language rather than the form's.
    private static string MissingData(IReadOnlyList<FormPersonAttributeStoredRow> attributes, Guid attributeId) => FormRecordPresentationPolicy.Text(
        FormDraftPolicy.Read<Dictionary<string, string>>(attributes.Single(attribute => attribute.Id == attributeId).NameJson),
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es");

    public static string Name(string json, string culture, string? originalCulture)
    {
        var names = FormDraftPolicy.Read<Dictionary<string, string>>(json);
        if (names.TryGetValue(culture, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        if (originalCulture is not null && names.TryGetValue(originalCulture, out value) && !string.IsNullOrWhiteSpace(value)) return value;
        return names.OrderBy(pair => pair.Key, StringComparer.Ordinal).First(pair => !string.IsNullOrWhiteSpace(pair.Value)).Value;
    }

    // Only the cultures the option has a text in: its catalog's original and, when present, the translation.
    private static Dictionary<string, StructuredFormCatalogOptionText> ManualTexts(FormCatalogStoredItemRow item)
    {
        var result = new Dictionary<string, StructuredFormCatalogOptionText>(StringComparer.Ordinal);
        foreach (var culture in Cultures)
            if (item.TextIn(culture) is { } text) result.Add(culture, new(text, culture == "en" ? item.DetailEn : item.DetailEs));
        return result;
    }

    private static Dictionary<string, StructuredFormCatalogOptionText> FilterTexts(
        FormCatalogFilterOptionResponse item, FormCatalogFilterDefinition definition) =>
        Cultures.ToDictionary(culture => culture, culture => new StructuredFormCatalogOptionText(
            definition.TextColumn == "active" ? FormCatalogOfferPolicy.LocalizeBoolean(item.Text, culture) : item.Text,
            definition.DetailColumn == "active" && item.Detail is not null
                ? FormCatalogOfferPolicy.LocalizeBoolean(item.Detail, culture) : item.Detail), StringComparer.Ordinal);

}

/// <summary>A question's catalog ready to offer, or the issue that blocks it (<see cref="Issue"/>).</summary>
internal sealed record FormCatalogQuestionSource(FormCatalogSourceRow? Catalog, IReadOnlyList<BusinessFormCatalogField> Fields,
    FormCatalogPresentation? Presentation, string? Containment, FormPersonRecipientDataRow? PersonData, string? Issue, string? MissingData)
{
    public static FormCatalogQuestionSource Blocked(string issue, FormPersonRecipientDataRow? personData, string? missingData = null) =>
        new(null, [], null, null, personData, issue, missingData);
    public override string ToString() => "FormCatalogQuestionSource { Content = [REDACTED] }";
}

// Local to one discovery for one recipient. Reuse options only when every input that affects their content agrees.
internal sealed record FormAssistantCatalogBatch(IReadOnlyDictionary<Guid, FormCatalogSourceRow> Catalogs, FormPersonRecipientDataRow? PersonData)
{
    internal Dictionary<FormAssistantCatalogOfferKey, FormAssistantCatalogOffer> Offers { get; } = [];
    public override string ToString() => "FormAssistantCatalogBatch { Content = [REDACTED] }";
}

internal sealed record FormAssistantCatalogOfferKey(Guid CatalogId, string? Containment, string Culture, Guid? GroupBy, string? Presentation)
{
    public override string ToString() => "FormAssistantCatalogOfferKey { Content = [REDACTED] }";
}

internal sealed record FormAssistantCatalogOffer(IReadOnlyList<StructuredFormCatalogOption> Options,
    StructuredFormCatalogGrouping? Grouping, bool ExceedsLimit)
{
    public override string ToString() => "FormAssistantCatalogOffer { Content = [REDACTED] }";
}

internal sealed record FormEntryRecipientFilterData(IReadOnlyList<FormPersonAttributeStoredRow> Attributes, IReadOnlyDictionary<string, string> Values)
{
    public static FormEntryRecipientFilterData From(IReadOnlyList<FormEntryRecipientFilterRow> rows) =>
        new(rows.Select(row => row.Attribute).ToArray(), rows.Where(row => row.Value is not null
            && (row.Attribute.Type != "Catalog" || row.OptionBelongs && Guid.TryParseExact(row.Value, "D", out _)))
            .ToDictionary(row => row.Attribute.Id.ToString("D"), row => row.Value!, StringComparer.Ordinal));

    public override string ToString() => "FormEntryRecipientFilterData { Content = [REDACTED] }";
}
