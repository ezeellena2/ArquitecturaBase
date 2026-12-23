using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>
/// «Mis pedidos»: <see cref="Search"/> busca en los títulos; <see cref="Type"/> es <c>problem</c> o <c>improvement</c>,
/// <see cref="State"/> se repite, uno por estado que se quiera ver (<c>sending</c>, <c>received</c>, <c>inProgress</c>, <c>resolved</c>,
/// <c>failed</c> o <c>deleted</c>), y <see cref="Scope"/> es <c>mine</c> (por omisión) o <c>all</c>, que pide <c>helpdesk.readall</c>. <see cref="Sort"/> admite <c>ticketNumber</c>, <c>createdAtUtc</c> (por
/// omisión <c>-createdAtUtc</c>), <c>type</c>, <c>title</c>, <c>requesterName</c> y <c>state</c>.
/// </summary>
public sealed record HelpdeskRequestsQuery
{
    public int Page { get; init; } = PagedRequest.DefaultPage;
    public int PageSize { get; init; } = PagedRequest.DefaultPageSize;
    public string? Sort { get; init; }
    public string? Search { get; init; }
    public string? Type { get; init; }
    public IReadOnlyList<string>? State { get; init; }
    public string? Scope { get; init; }

    public override string ToString() => $"HelpdeskRequestsQuery {{ Page = {Page}, PageSize = {PageSize}, Sort = {Sort}, Type = {Type}, State = {string.Join(", ", State ?? [])}, Scope = {Scope}, Search = [REDACTED] }}";
}
