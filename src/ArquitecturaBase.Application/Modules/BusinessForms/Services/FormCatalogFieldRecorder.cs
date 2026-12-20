using System.Text.Json;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormCatalogFieldRecorder(IFormCatalogReader reader)
{
    // items are the stored options the save validates and itemInputs the ones it sends: a catalog field that keeps its type and
    // source reads from its source only the options they name (EC-7).
    public async Task<Result<FormCatalogFieldPreparation>> PrepareAsync(BusinessFormCatalog catalog,
        IReadOnlyList<BusinessFormCatalogItem> items, IReadOnlyList<FormCatalogFieldSaveRequest?>? inputs,
        FormCatalogPresentation? presentation, IReadOnlyList<Guid>? confirmedRemovals, bool canReadForms, CancellationToken ct,
        IReadOnlyList<FormCatalogManualItemSaveRequest?>? itemInputs = null)
    {
        var original = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson);
        var byId = original.ToDictionary(field => field.Id);
        var resolved = new List<BusinessFormCatalogField>();
        var identityMap = new Dictionary<string, Guid>(StringComparer.Ordinal);
        if (inputs is null) resolved.AddRange(original);
        else
        {
            if (inputs.Count > BusinessFormCatalog.MaxFields) return FieldErrors.On(FormCatalogErrors.TooManyFields, "fields");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<Guid>();
            for (var index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];
                var path = $"fields[{index}]";
                if (input is null || input.Name is null || input.Type is null || input.Role is null || string.IsNullOrEmpty(input.Key))
                    return FieldErrors.On(FormCatalogErrors.FieldInvalid, path);
                if (!keys.Add(input.Key)) return FieldErrors.On(FormCatalogErrors.FieldKeyDuplicate, path + ".key");
                BusinessFormCatalogField? prior = null;
                if (input.Id is { } supplied && (!byId.TryGetValue(supplied, out prior) || !seen.Add(supplied)))
                    return FieldErrors.On(FormCatalogErrors.FieldInvalid, path + ".id");
                if (prior is not null && prior.Key != input.Key) return FieldErrors.On(FormCatalogErrors.FieldInvalid, path + ".key");
                if (prior is null && (string.IsNullOrWhiteSpace(input.LocalId) || input.Required))
                    return FieldErrors.On(FormCatalogErrors.FieldInvalid, path + (input.Required ? ".required" : ".localId"));
                var id = prior?.Id ?? BusinessFormCatalogField.CreateIdentity();
                var names = input.Name.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value!.Trim(), StringComparer.Ordinal);
                var field = new BusinessFormCatalogField(id, input.Key, names, input.Type, input.SourceCatalogId,
                    input.Required, input.Unique, input.Min, input.Max, input.MaxLength, input.Role, input.Position, input.IsActive);
                if (FormCatalogFieldPolicy.InvalidRule(field) is { } rule) return FieldErrors.On(FormCatalogErrors.FieldInvalid, path + "." + rule);
                field = FormCatalogFieldPolicy.CanonicalRules(field);
                if (prior is null && !identityMap.TryAdd(input.LocalId!, id)) return FieldErrors.On(FormCatalogErrors.FieldInvalid, path + ".localId");
                resolved.Add(field);
            }
            if (original.Any(field => !seen.Contains(field.Id))) return FieldErrors.On(FormCatalogErrors.FieldInvalid, "fields");
        }
        var removedIds = resolved.Where(field => !field.IsActive && byId.TryGetValue(field.Id, out var old) && old.IsActive).Select(field => field.Id);
        var changedIds = resolved.Where(field => field.IsActive && byId.TryGetValue(field.Id, out var old) && old.IsActive && ChangedProperty(old, field) is not null)
            .Select(field => field.Id);
        var checkedIds = removedIds.Concat(changedIds).ToArray();
        var fieldUses = checkedIds.Length == 0 ? [] : await reader.ListFieldUsageAsync(catalog.Id, checkedIds, ct);
        var usesByField = fieldUses.ToLookup(use => use.FieldId);
        var culture = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
        for (var index = 0; index < resolved.Count; index++)
        {
            var field = resolved[index];
            if (!byId.TryGetValue(field.Id, out var prior) || !prior.IsActive) continue;
            if (field.IsActive)
            {
                // A filter's match needs the field's role, type and source as they are; a question that only shows the field does not.
                var filters = usesByField[field.Id].Where(use => use.ByMatch).ToArray();
                if (filters.Length > 0 && ChangedProperty(prior, field) is { } property)
                    return InUse(FormCatalogFieldUsagePolicy.Describe(filters, canReadForms), $"fields[{index}].{property}");
                continue;
            }
            var fieldKey = field.Id.ToString("D");
            if (presentation?.Title?.Contains(fieldKey) == true || presentation?.Description?.Contains(fieldKey) == true)
            {
                var names = FormDraftPolicy.Read<Dictionary<string, string>>(catalog.NameJson);
                return InUse([new(null, FormRecordPresentationPolicy.Text(names, culture), null, null, "Catalog")], $"fields[{index}].isActive");
            }
            var uses = FormCatalogFieldUsagePolicy.Describe(usesByField[field.Id], canReadForms);
            if (uses.Length > 0) return InUse(uses, $"fields[{index}].isActive");
            var count = items.Count(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson).ContainsKey(field.Id.ToString("D")));
            if (count > 0 && confirmedRemovals?.Contains(field.Id) != true)
                return FieldErrors.OnWithMetadata(FormCatalogErrors.FieldDetails(FormCatalogErrors.FieldRemovalNotConfirmed,
                    new Dictionary<string, object?> { ["count"] = count }), $"fields[{index}].isActive");
        }
        if (!ValidPresentation(catalog, resolved, presentation)) return FieldErrors.On(FormCatalogErrors.PresentationInvalid, "presentation");
        var sources = new Dictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>();
        var namedOptions = new Dictionary<Guid, HashSet<Guid>>();
        // An inactive field is validated again, against its source, only when this save rewrites its values or narrows its rules.
        // EC-7: only the source options the validated values name are read; a conversion adds whole sources (WithConversionSourcesAsync).
        foreach (var field in resolved.Where(field => field.Type == "catalog" && (field.IsActive || byId.TryGetValue(field.Id, out var old)
            && (old.Type != field.Type || old.SourceCatalogId != field.SourceCatalogId || FormCatalogFieldPolicy.ChangedRules(old, field).Count > 0))))
        {
            if (field.SourceCatalogId is not { } sourceId || sourceId == catalog.Id) return FieldErrors.On(FormCatalogErrors.FieldInvalid, $"fields[{resolved.IndexOf(field)}].sourceCatalogId");
            if (!namedOptions.TryGetValue(sourceId, out var named))
            {
                var source = await reader.FindSourceAsync(sourceId, ct);
                if (source is null || !source.IsActive || !FormCatalogKindPolicy.HasItems(source.Kind)) return FieldErrors.On(FormCatalogErrors.FieldInvalid, $"fields[{resolved.IndexOf(field)}].sourceCatalogId");
                namedOptions.Add(sourceId, named = []);
            }
            named.UnionWith(NamedOptions(field, items, itemInputs));
        }
        foreach (var (sourceId, named) in namedOptions)
            sources.Add(sourceId, named.Count == 0 ? [] : await reader.ListItemsByIdsAsync(named, [sourceId], ct));
        var stored = catalog.SetFields(resolved, presentation is null ? null : JsonSerializer.Serialize(presentation, JsonSerializerOptions.Web));
        if (stored.IsFailure) return FieldErrors.On(stored.Error, "fields");
        var canonical = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson);
        return new FormCatalogFieldPreparation(new(canonical, sources,
            canonical.Where(field => byId.TryGetValue(field.Id, out var old) && (field.Type != old.Type || field.SourceCatalogId != old.SourceCatalogId)).Select(field => field.Id).ToHashSet(),
            canonical.Where(field => field.IsActive && field.Required && byId.TryGetValue(field.Id, out var old) && !old.Required).Select(field => field.Id).ToHashSet(),
            byId, culture), identityMap);
    }

    // A field that changes type or source resolves any code or text of its new source, and shows its saved options by their text (the
    // content when it becomes text, the attempted value of a row that does not convert), so it reads its new source and its previous
    // one whole, inactive options included; the previous one is only read for those texts, so it need not be active. Only a save that
    // reviews every option converts a field, under the write locks (EC-7).
    public async Task<FormCatalogFieldContext> WithConversionSourcesAsync(FormCatalogFieldContext context, CancellationToken ct)
    {
        if (context.TypeChanges.Count == 0) return context;
        var sources = new Dictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>(context.Sources);
        var whole = new HashSet<Guid>();
        foreach (var field in context.Fields.Where(field => context.TypeChanges.Contains(field.Id)))
        {
            var previous = context.Previous[field.Id];
            foreach (var sourceId in new[] { field.Type == "catalog" ? field.SourceCatalogId : null, previous.Type == "catalog" ? previous.SourceCatalogId : null })
                if (sourceId is { } id && whole.Add(id)) sources[id] = await reader.ListAllItemsAsync(id, ct);
        }
        return context with { Sources = sources };
    }

    // The source options a field's values name in these options as this save leaves them: the value sent, or the stored one it keeps.
    private static IEnumerable<Guid> NamedOptions(BusinessFormCatalogField field, IReadOnlyList<BusinessFormCatalogItem> items,
        IReadOnlyList<FormCatalogManualItemSaveRequest?>? itemInputs)
    {
        var key = field.Id.ToString("D");
        var sent = (itemInputs ?? []).Where(input => input?.Fields?.ContainsKey(key) == true).ToArray();
        var replaced = sent.Where(input => input!.ItemId is not null).Select(input => input!.ItemId!.Value).ToHashSet();
        var stored = items.Where(item => !replaced.Contains(item.Id))
            .Select(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson).TryGetValue(key, out var value) ? FormCatalogFieldPolicy.Input(value) : null);
        return stored.Concat(sent.Select(input => input!.Fields![key]))
            .Select(value => Guid.TryParse(value?.Trim(), out var id) ? id : (Guid?)null).OfType<Guid>();
    }

    private static string? ChangedProperty(BusinessFormCatalogField prior, BusinessFormCatalogField field) =>
        field.Role != prior.Role ? "role" : field.Type != prior.Type ? "type" : field.SourceCatalogId != prior.SourceCatalogId ? "sourceCatalogId" : null;

    private static ValidationError InUse(IReadOnlyList<FormCatalogFieldUsageResponse> uses, string path) =>
        FieldErrors.OnWithMetadata(FormCatalogErrors.FieldDetails(FormCatalogErrors.FieldInUse, new Dictionary<string, object?> { ["uses"] = uses }), path);

    public static bool ValidPresentation(BusinessFormCatalog catalog, IReadOnlyList<BusinessFormCatalogField> fields, FormCatalogPresentation? presentation) =>
        FormCatalogPresentationPolicy.ValidConfiguration(presentation, fields, catalog.ValueType.ToString());
}
