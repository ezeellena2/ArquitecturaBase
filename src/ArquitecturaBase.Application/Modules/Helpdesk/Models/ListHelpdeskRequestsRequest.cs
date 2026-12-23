using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// La lista de «Mis pedidos»: <see cref="PagedRequest.Search"/> busca en los títulos; <see cref="Type"/> y <see cref="States"/>
/// filtran con los textos del contrato (<see cref="HelpdeskRequestCodes"/>; los estados, de los seis que se ven, y trae los pedidos en
/// alguno) y <see cref="Scope"/> es <c>mine</c> (por omisión) o <c>all</c>, que pide <c>helpdesk.readall</c>.
/// </summary>
public sealed record ListHelpdeskRequestsRequest : PagedRequest
{
    public const string MineScope = "mine";
    public const string AllScope = "all";

    public static IReadOnlyCollection<string> SortableFields { get; } =
        ["ticketNumber", "createdAtUtc", "type", "title", "requesterName", "state"];

    public string? Type { get; init; }
    public IReadOnlyList<string> States { get; init; } = [];
    public string? Scope { get; init; }

    public override string ToString() => $"ListHelpdeskRequestsRequest {{ Page = {Page}, PageSize = {PageSize}, Sort = {Sort}, Type = {Type}, States = {string.Join(", ", States)}, Scope = {Scope}, Search = [REDACTED] }}";
}
