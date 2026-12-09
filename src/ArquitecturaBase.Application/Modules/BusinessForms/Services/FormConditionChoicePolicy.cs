using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormConditionChoicePolicy(IFormCatalogReader catalogs,IFormCatalogFilterReader filters)
{
    public async Task<IReadOnlyDictionary<Guid,IReadOnlyList<FormRuleConditionChoiceResponse>>> ReadAsync(Guid actor,IReadOnlyList<CanonicalFormField> questions,string culture,CancellationToken cancellationToken)
    {
        var byCatalog=new Dictionary<Guid,IReadOnlyList<FormRuleConditionChoiceResponse>>();
        var choices=new Dictionary<Guid,IReadOnlyList<FormRuleConditionChoiceResponse>>();
        foreach(var field in questions.Where(field=>field.Type is ("choice" or "multiChoice")&&field.Source?.Catalog is not null))
        {
            var catalogId=field.Source!.Catalog!.Value;
            if(!byCatalog.TryGetValue(catalogId,out var options))
            {
                options=await ReadCatalogAsync(actor,catalogId,culture,cancellationToken);
                byCatalog.Add(catalogId,options);
            }
            choices.Add(field.FieldId,options);
        }
        return choices;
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
    private async Task<IReadOnlyList<FormRuleConditionChoiceResponse>> ReadCatalogAsync(Guid actor, Guid catalogId, string culture, CancellationToken cancellationToken)
    {
        var catalog = await catalogs.FindAsync(catalogId,cancellationToken);
        if (catalog is null) return [];
        if (catalog.Kind == "Filters")
        {
            if (catalog.FiltersJson is null) return [];
            var definition = FormDraftPolicy.Read<FormCatalogFilterDefinition>(catalog.FiltersJson);
            var preview = await filters.FindPreviewAsync(actor, definition,cancellationToken);
            return preview.Items.Select(item => new FormRuleConditionChoiceResponse(item.Id,
                definition.TextColumn == "active" ? FormCatalogOfferPolicy.LocalizeBoolean(item.Text,culture) : item.Text)).ToArray();
        }
        var items = await catalogs.ListAllItemsAsync(catalogId, cancellationToken);
        return items.Select(item => new FormRuleConditionChoiceResponse(item.Id, item.TextFor(culture))).ToArray();
    }
}
