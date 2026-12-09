using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormConditionChoicePolicy(IFormCatalogReader catalogs,IFormCatalogFilterReader filters)
{
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FormRuleConditionChoiceResponse>>> ReadAsync(Guid actor,
        IReadOnlyList<CanonicalFormField> questions, IReadOnlyList<FormRecordCondition> saved, string culture, CancellationToken cancellationToken)
    {
        var fields = questions.Where(field => field.Type is ("choice" or "multiChoice") && field.Source?.Catalog is not null).ToArray();
        var catalogsById = new Dictionary<Guid, FormCatalogStoredRow?>();
        foreach (var catalogId in fields.Select(field => field.Source!.Catalog!.Value).Distinct())
            catalogsById.Add(catalogId, await catalogs.FindAsync(catalogId, cancellationToken));

        var idsByField = saved.SelectMany(condition => (condition.Values ?? []).Select(value => (condition.FieldId,
                Id: Guid.TryParse(value, out var id) ? (Guid?)id : null)))
            .Where(value => value.Id is not null).ToLookup(value => value.FieldId, value => value.Id!.Value);
        var storedCatalogIds = catalogsById.Where(pair => pair.Value is { } catalog && FormCatalogKindPolicy.HasItems(catalog.Kind))
            .Select(pair => pair.Key).ToArray();
        var savedIds = fields.SelectMany(field => idsByField[field.FieldId]).Distinct().ToArray();
        var byId = (await catalogs.ListItemsByIdsAsync(savedIds, storedCatalogIds, cancellationToken)).ToDictionary(item => item.Id);
        var filtersByCatalog = new Dictionary<Guid, IReadOnlyList<FormRuleConditionChoiceResponse>>();
        var choices = new Dictionary<Guid, IReadOnlyList<FormRuleConditionChoiceResponse>>();
        foreach (var field in fields)
        {
            var catalogId = field.Source!.Catalog!.Value;
            if (catalogsById[catalogId] is { Kind: "Filters" } found)
            {
                if (!filtersByCatalog.TryGetValue(catalogId, out var options))
                    filtersByCatalog.Add(catalogId, options = await ReadFiltersAsync(actor, found, culture, cancellationToken));
                choices.Add(field.FieldId, options);
                continue;
            }
            choices.Add(field.FieldId, idsByField[field.FieldId].Distinct().Select(id => byId.GetValueOrDefault(id))
                .OfType<FormCatalogStoredItemRow>().Where(item => item.CatalogId == catalogId)
                .OrderBy(item => item.Position).ThenBy(item => item.Id)
                .Select(item => new FormRuleConditionChoiceResponse(item.Id, item.TextFor(culture))).ToArray());
        }
        return choices;
    }

    public async Task<Result<PagedResult<FormRuleConditionChoiceResponse>>> ListOptionsAsync(Guid actor, Guid fieldId,
        IReadOnlyList<CanonicalFormField> questions, ListFormCatalogItemsRequest request, CancellationToken cancellationToken)
    {
        var question = questions.FirstOrDefault(field => field.FieldId == fieldId && field.Type is ("choice" or "multiChoice"));
        if (question?.Source?.Catalog is not { } catalogId || await catalogs.FindAsync(catalogId, cancellationToken) is not { } catalog)
            return FormEntryErrors.QuestionNotFound;
        if (catalog.Kind == "Filters")
        {
            var options = await ReadFiltersAsync(actor, catalog, request.DisplayCulture, cancellationToken);
            var search = request.Search?.Trim();
            var matching = string.IsNullOrEmpty(search) ? options
                : options.Where(option => option.Label.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            return new PagedResult<FormRuleConditionChoiceResponse>(
                matching.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToArray(),
                request.Page, request.PageSize, matching.Count);
        }
        var page = await catalogs.ListItemsAsync(catalogId, request, cancellationToken);
        return new PagedResult<FormRuleConditionChoiceResponse>(
            page.Items.Select(item => Choice(item, request.DisplayCulture)).ToArray(), page.Page, page.PageSize, page.TotalCount);
    }

    private static FormRuleConditionChoiceResponse Choice(FormCatalogItemResponse item, string culture)
    {
        var label = item.Text.GetValueOrDefault(culture);
        if (string.IsNullOrWhiteSpace(label)) label = item.Text.GetValueOrDefault(culture == "en" ? "es" : "en");
        return new(item.Id, label ?? "");
    }
    public static Guid[] ReferencedCatalogIds(IReadOnlyList<CanonicalFormField> questions, IReadOnlyList<IReadOnlyList<FormRecordCondition>> groups)
    {
        var ids = new HashSet<Guid>();
        foreach (var group in groups)
            foreach (var condition in group)
            {
                if (condition.Operator is "answered" or "unanswered" or "notAsked" || condition.Values is not { Count: > 0 }) continue;
                var field = questions.FirstOrDefault(question => question.FieldId == condition.FieldId);
                if (field?.Type is ("choice" or "multiChoice") && field.Source?.Catalog is { } catalogId)
                    ids.Add(catalogId);
            }
        return [.. ids.Order()];
    }
    // F16: the catalog lock is already held. A saved condition can name an inactive option while it still belongs to the source.
    // Filter catalogs are resolved by their query at use time.
    public async Task<(int Group, int Index)?> FindUnavailableAsync(IReadOnlyList<CanonicalFormField> questions,
        IReadOnlyList<IReadOnlyList<FormRecordCondition>> groups, CancellationToken cancellationToken)
    {
        var withItems = new Dictionary<Guid, bool>();
        var relevant = new List<(int Group, int Index, Guid CatalogId, IReadOnlyList<string> Values)>();
        for (var group = 0; group < groups.Count; group++)
        {
            for (var index = 0; index < groups[group].Count; index++)
            {
                var condition = groups[group][index];
                if (condition.Operator is "answered" or "unanswered" or "notAsked" || condition.Values is not { Count: > 0 }) continue;
                var field = questions.FirstOrDefault(question => question.FieldId == condition.FieldId);
                if (field?.Type is not ("choice" or "multiChoice") || field.Source?.Catalog is not { } catalogId) continue;
                if (!withItems.TryGetValue(catalogId, out var has))
                {
                    var catalog = await catalogs.FindAsync(catalogId, cancellationToken);
                    withItems[catalogId] = has = catalog is null || FormCatalogKindPolicy.HasItems(catalog.Kind);
                }
                if (has) relevant.Add((group, index, catalogId, condition.Values));
            }
        }
        if (relevant.Count == 0) return null;
        var optionIds = relevant.SelectMany(condition => condition.Values)
            .Select(value => Guid.TryParse(value, out var id) ? (Guid?)id : null).OfType<Guid>().Distinct().ToArray();
        var catalogIds = relevant.Select(condition => condition.CatalogId).Distinct().ToArray();
        var options = await catalogs.ListItemsByIdsAsync(optionIds, catalogIds, cancellationToken);
        var matches = options.Select(option => (option.CatalogId, option.Id)).ToHashSet();
        foreach (var item in relevant)
        {
            if (item.Values.Any(value => !Guid.TryParse(value, out var id) || !matches.Contains((item.CatalogId, id))))
                return (item.Group, item.Index);
        }
        return null;
    }
    private async Task<IReadOnlyList<FormRuleConditionChoiceResponse>> ReadFiltersAsync(Guid actor, FormCatalogStoredRow catalog,
        string culture, CancellationToken cancellationToken)
    {
        if (catalog.FiltersJson is null) return [];
        var definition = FormDraftPolicy.Read<FormCatalogFilterDefinition>(catalog.FiltersJson);
        var preview = await filters.FindPreviewAsync(actor, definition, cancellationToken);
        return preview.Items.Select(item => new FormRuleConditionChoiceResponse(item.Id,
            definition.TextColumn == "active" ? FormCatalogOfferPolicy.LocalizeBoolean(item.Text, culture) : item.Text)).ToArray();
    }
}
