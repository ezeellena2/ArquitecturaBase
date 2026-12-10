using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Api.Modules.ExternalDatabases.Contracts;

public sealed record ListExternalDatabasesQuery
{
    public int Page { get; init; } = PagedRequest.DefaultPage;
    public int? PageSize { get; init; }
    public string? Sort { get; init; }
    public string? Search { get; init; }
    public string? Status { get; init; }

    internal ListExternalDatabasesRequest ToRequest(int defaultPageSize) => new()
    {
        Page = Page,
        PageSize = PageSize ?? defaultPageSize,
        Sort = Sort,
        Search = Search,
        Status = Status,
    };
}
