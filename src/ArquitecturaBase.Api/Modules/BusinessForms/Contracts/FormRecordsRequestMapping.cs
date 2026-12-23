using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;

internal static class FormRecordsRequestMapping
{
    public static FormRecordFacetRequest Map(FormRecordFacetHttpRequest request) => new()
    {
        Filter = Map(request.Filter), Dimension = request.Dimension, FieldId = request.FieldId, Page = request.Page,
        PageSize = request.PageSize, Sort = request.Sort, Search = request.Search,
    };

    public static ListFormRecordsRequest Map(FormRecordsSearchHttpRequest request) => new()
    {
        Page = request.Page, PageSize = request.PageSize, Sort = request.Sort, SortFieldId = request.SortFieldId,
        SortCatalogFieldId = request.SortCatalogFieldId, SortResultId = request.SortResultId,
        VersionIds = request.VersionIds ?? [], ActorIds = request.ActorIds ?? [], ReceivedFromUtc = request.ReceivedFromUtc, ReceivedToUtc = request.ReceivedToUtc,
        States = request.States ?? [], EnteredInApp = request.EnteredInApp, UnresolvedActions = request.UnresolvedActions, Search = request.Search, Conditions = request.Conditions?.Select(condition => condition is null ? null! : new FormRecordCondition(condition.FieldId, condition.Operator, condition.Values)).ToArray() ?? [],
    };
}
