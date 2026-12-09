using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
internal sealed partial class FormResponseReader
{
    public Task<PagedResult<FormResponseFacetLabelResponse>> ListFacetOptionsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request,
        CancellationToken cancellationToken) =>
        FacetOptions(definition, request, FacetField(definition, request))
            .Select(option => new FormResponseFacetLabelResponse(option.Id, option.Label))
            .ToPagedResultAsync(request, cancellationToken);

    public Task<PagedResult<FormResponseFacetOptionResponse>> ListFacetsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CancellationToken cancellationToken)
    {
        var filter = request.Filter with
        {
            ActorIds = request.Dimension == "actor" ? [] : request.Filter.ActorIds,
            VersionIds = request.Dimension == "version" ? [] : request.Filter.VersionIds,
        };
        var field = FacetField(definition, request);
        var options = FacetOptions(definition, request, field);
        var matching = Filter(definition, filter, field?.FieldId);
        IQueryable<FormResponseFacetOptionResponse> counted;
        if (request.Dimension == "actor")
        {
            counted = options.Select(option => new FormResponseFacetOptionResponse(option.Id, option.Label,
                matching.Count(record => record.ActorUserId == option.ValueId)));
        }
        else if (request.Dimension == "version")
        {
            counted = options.Select(option => new FormResponseFacetOptionResponse(option.Id, option.Label,
                matching.Count(record => record.VersionId == option.ValueId)));
        }
        else if (request.Dimension == "presence")
        {
            var fieldId = field!.FieldId;
            var versions = definition.Versions.Where(version => definition.Schemas[version.Id].Questions.Any(question => question.FieldId == fieldId))
                .Select(version => version.Id).ToArray();
            var values = dbContext.Set<BusinessFormRecordValue>().Where(value => value.DefinitionId == definition.Id && value.FieldId == fieldId);
            var files = dbContext.Set<BusinessFormRecordFile>().Where(file => file.DefinitionId == definition.Id && file.FieldId == fieldId);
            counted = options.Select(option => new FormResponseFacetOptionResponse(option.Id, option.Label,
                option.Id == "notAsked" ? matching.Count(record => !versions.Contains(record.VersionId))
                    : option.Id == "answered" ? matching.Count(record => values.Any(value => value.RecordId == record.Id)
                        || files.Any(file => file.RecordId == record.Id))
                    : matching.Count(record => !values.Any(value => value.RecordId == record.Id) && !files.Any(file => file.RecordId == record.Id))));
        }
        else
        {
            var fieldId = field!.FieldId;
            // A question of the block counts the responses with an item that has the option and meets, in that same item, the
            // other conditions of the block.
            var values = dbContext.Set<BusinessFormRecordValue>().Where(value => value.DefinitionId == definition.Id && value.FieldId == fieldId);
            if (field.Repeated == true && FormResponseQuery.SameItem(FormResponseQuery.ItemConditions(dbContext, definition, filter, fieldId)) is { } item)
                values = values.Where(value => item.Any(same => same.RecordId == value.RecordId && same.Row == value.Row));
            counted = field.Type == "boolean"
                ? options.Select(option => new FormResponseFacetOptionResponse(option.Id, option.Label,
                    matching.Count(record => values.Any(value => value.RecordId == record.Id && value.BooleanValue == (option.Id == "true")))))
                : options.Select(option => new FormResponseFacetOptionResponse(option.Id, option.Label,
                    matching.Count(record => values.Any(value => value.RecordId == record.Id && value.ChoiceId != null && value.ChoiceId == option.ValueId))));
        }
        return counted.ToPagedResultAsync(request, cancellationToken);
    }

    private static CanonicalFormField? FacetField(FormResponseDefinitionRow definition, FormRecordFacetRequest request) =>
        request.Dimension is "choice" or "presence"
            ? FormResponseQuery.Questions(definition).First(question => question.FieldId == request.FieldId) : null;

    private IQueryable<FacetLabel> FacetOptions(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CanonicalFormField? field)
    {
        var culture = request.Filter.DisplayCulture;
        // Labels come from the whole form, or just the person's responses if they can only read their own.
        var universe = dbContext.Set<BusinessFormRecord>().AsNoTracking().Where(record => record.DefinitionId == definition.Id);
        var owned = request.Filter.OwnerUserId is { } owner ? universe.Where(record => record.ActorUserId == owner) : null;
        var options = request.Dimension switch
        {
            "actor" => (owned ?? universe).Select(record => record.ActorUserId).Distinct().Select(id => new FacetLabel
            {
                Id = id.ToString(), ValueId = id,
                Label = dbContext.Users.Where(user => user.Id == id).Select(user => user.DisplayName).FirstOrDefault() ?? "",
            }),
            "version" => ConstantOptions(definition.Versions.Select(version => new FacetLabel(version.Id.ToString(),
                version.Number.ToString(CultureInfo.InvariantCulture), version.Id, version.Number)).ToArray()),
            "presence" => ConstantOptions([new("answered", "answered"), new("unanswered", "unanswered"), new("notAsked", "notAsked")]),
            _ when field!.Type == "boolean" => ConstantOptions([new("true", "true"), new("false", "false")]),
            _ when field!.Source?.Catalog is { } catalogId => CatalogOptions(definition, field.FieldId, catalogId, culture, owned),
            _ => ConstantOptions(FormResponseQuery.QuestionVersions(definition).Where(item => item.Question.FieldId == field!.FieldId)
                .SelectMany(item => (item.Question.Options ?? []).Select(option => (item.Version, Option: option)))
                .DistinctBy(item => item.Option.ChoiceId).Select(item => new FacetLabel(item.Option.ChoiceId.ToString(),
                    Text(item.Option.Label, item.Version.DisplayCulture(culture)), item.Option.ChoiceId)).ToArray()),
        };
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var pattern = LikePatterns.Contains(request.Search.Trim());
            options = options.Where(option => EF.Functions.ILike(option.Label, pattern, LikePatterns.EscapeCharacter));
        }
        var sortable = new Dictionary<string, Expression<Func<FacetLabel, object?>>>(StringComparer.OrdinalIgnoreCase)
            { ["label"] = request.Dimension == "version" ? option => option.NumericOrder : option => option.Label };
        return options.ApplySort(SortDescriptor.Parse(request.Sort), sortable, new("label", false), option => option.Id);
    }

    private IQueryable<FacetLabel> CatalogOptions(FormResponseDefinitionRow definition, Guid fieldId, Guid catalogId, string culture,
        IQueryable<BusinessFormRecord>? owned)
    {
        var labels = FormResponseQuery.ReferenceLabels(dbContext, definition, culture).Where(value => value.FieldId == fieldId && value.CatalogId == catalogId);
        if (owned is not null) labels = labels.Where(value => owned.Any(record => record.Id == value.RecordId));
        return labels.GroupBy(value => value.ItemId).Select(group => new FacetLabel
        {
            Id = group.Key.ToString(), ValueId = group.Key,
            Label = group.OrderByDescending(value => value.Id).Select(value => value.Label).First(),
        });
    }

    private IQueryable<FacetLabel> ConstantOptions(IReadOnlyList<FacetLabel> options) => dbContext.Database.SqlQueryRaw<FacetLabel>("""
        SELECT value->>'id' AS "Id", value->>'label' AS "Label", (value->>'valueId')::uuid AS "ValueId",
            (value->>'numericOrder')::bigint AS "NumericOrder"
        FROM jsonb_array_elements({0}::jsonb) AS value
        """, JsonSerializer.Serialize(options, JsonSerializerOptions.Web));

    private sealed class FacetLabel
    {
        public FacetLabel() { }
        public FacetLabel(string id, string label, Guid? valueId = null, long numericOrder = 0)
        {
            Id = id;
            Label = label;
            ValueId = valueId;
            NumericOrder = numericOrder;
        }
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
        public Guid? ValueId { get; init; }
        public long NumericOrder { get; init; }
    }
}
