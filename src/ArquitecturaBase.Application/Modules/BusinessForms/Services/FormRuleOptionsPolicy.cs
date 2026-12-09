using System.Globalization;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormRuleOptionsPolicy(IFormRuleReader reader, FormConditionChoicePolicy choiceOptions, IEnumerable<IStructuredRecordIssuer> issuers)
{
    public async Task<FormRuleOptionsResponse?> ReadAsync(Guid actor, Guid definitionId, CancellationToken cancellationToken)
    {
        var options = await ReadSaveOptionsAsync(definitionId, cancellationToken);
        if (options is null) return null;
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
        var current = await reader.FindCurrentAsync(definitionId, cancellationToken);
        var saved = current is null ? [] : FormDraftPolicy.Read<FormRule[]>(current.RulesJson).SelectMany(rule => rule.Conditions).ToArray();
        var choices = await choiceOptions.ReadAsync(actor, options.Questions, saved, culture, cancellationToken);
        return options with { ConditionChoices = choices, PagedConditionChoices = true };
    }
    public async Task<FormRuleOptionsResponse?> ReadSaveOptionsAsync(Guid definitionId, CancellationToken cancellationToken)
    {
        var definition = await reader.FindDefinitionAsync(definitionId, cancellationToken);
        if (definition is null) return null;
        return new FormRuleOptionsResponse(definition.Id, FormDraftPolicy.Read<Dictionary<string,string>>(definition.NameJson), definition.OriginalCulture,
            Questions(definition), await reader.ListRolesAsync(cancellationToken)) { Issuers = Issuers(definition) };
    }
    public async Task<Result<PagedResult<FormRuleConditionChoiceResponse>>> ListConditionOptionsAsync(Guid actor, Guid definitionId, Guid fieldId,
        ListFormCatalogItemsRequest request, CancellationToken cancellationToken)
    {
        var definition = await reader.FindDefinitionAsync(definitionId, cancellationToken);
        if (definition is null) return FormDefinitionErrors.NotFound;
        return await choiceOptions.ListOptionsAsync(actor, fieldId, Questions(definition), request, cancellationToken);
    }

    private static CanonicalFormField[] Questions(FormRuleDefinitionRow definition) =>
        FormDraftPolicy.Read<FormQuestionSchema>(definition.SchemaJson).Fields
            .Concat(definition.HistoricalSchemas.OrderByDescending(version => version.Number)
                .SelectMany(version => FormDraftPolicy.Read<FormVersionSchema>(version.SchemaJson).Questions))
            .DistinctBy(field => field.FieldId).ToArray();
    public Task<(int Group, int Index)?> FindUnavailableAsync(FormRuleOptionsResponse options, IReadOnlyList<FormRule> rules,
        CancellationToken cancellationToken) =>
        choiceOptions.FindUnavailableAsync(options.Questions, [.. rules.Select(rule => rule.Conditions)], cancellationToken);
    // An issuer is offered only on a form copied from its standard and carrying its bound data.
    private FormRuleIssuerResponse[]? Issuers(FormRuleDefinitionRow definition)
    {
        if (definition.StandardKey is not { } key || definition.StandardBindingsJson is null) return null;
        var available = issuers.Where(issuer => issuer.StandardKey == key)
            .Select(issuer => new FormRuleIssuerResponse(issuer.IssuerId, issuer.Name, issuer.ResultFields)).ToArray();
        return available.Length == 0 ? null : available;
    }
}
