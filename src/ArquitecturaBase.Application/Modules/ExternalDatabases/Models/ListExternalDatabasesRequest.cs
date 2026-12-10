using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed record ListExternalDatabasesRequest : PagedRequest
{
    public static IReadOnlyCollection<string> SortableFields { get; } =
        ["code", "name", "destination", "databaseName", "isEnabled", "lastTestStatus", "lastTestedAtUtc"];

    public string? Status { get; init; }
}
