using System.Text.Json.Serialization;
using ArquitecturaBase.Application.Common.Pagination;
namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;
public sealed record FormRecordsQuery(int Page = PagedRequest.DefaultPage, int PageSize = PagedRequest.DefaultPageSize, string? Sort = null,
    Guid? SortFieldId = null, IReadOnlyList<Guid>? VersionIds = null, IReadOnlyList<string>? State = null, bool? EnteredInApp = null,
    Guid? SortCatalogFieldId = null, string? SortResultId = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FormRecordsSearchHttpRequest(int Page = PagedRequest.DefaultPage, int PageSize = PagedRequest.DefaultPageSize, string? Sort = null,
    Guid? SortFieldId = null, IReadOnlyList<Guid>? VersionIds = null, IReadOnlyList<Guid>? ActorIds = null,
    DateTime? ReceivedFromUtc = null, DateTime? ReceivedToUtc = null, string? Search = null, IReadOnlyList<FormRecordConditionHttpRequest>? Conditions = null, IReadOnlyList<string>? States = null,
    bool? EnteredInApp = null, bool? UnresolvedActions = null, Guid? SortCatalogFieldId = null, string? SortResultId = null)
{ public override string ToString() => "FormRecordsSearchHttpRequest { Content = [REDACTED] }"; }
public sealed record FormRecordConditionHttpRequest(Guid FieldId, string Operator, IReadOnlyList<string>? Values)
{ public override string ToString() => "FormRecordConditionHttpRequest { Values = [REDACTED] }"; }
public sealed record FormRecordFacetHttpRequest(FormRecordsSearchHttpRequest Filter, string Dimension, Guid? FieldId = null,
    int Page = 1, int PageSize = 20, string? Sort = null, string? Search = null)
{ public override string ToString() => "FormRecordFacetHttpRequest { Content = [REDACTED] }"; }

// ResultColumns: the ids of the result data (RE1-A) that go, as the sheet names them; null is all of them.
public sealed record FormExportHttpRequest(FormRecordsSearchHttpRequest Filter, IReadOnlyList<Guid>? Columns, IReadOnlyList<FormExportCatalogFieldHttpRequest?>? CatalogFields = null,
    bool IncludeVoided = false, IReadOnlyList<string?>? ResultColumns = null)
{ public override string ToString() => "FormExportHttpRequest { Content = [REDACTED] }"; }

public sealed record FormExportCatalogFieldHttpRequest(Guid QuestionId, Guid FieldId);
