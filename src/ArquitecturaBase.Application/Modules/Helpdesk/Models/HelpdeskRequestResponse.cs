namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Un pedido como lo ve quien lo pidió: la clave del ticket mientras no existe es null; el tipo (<c>problem</c>,
/// <c>improvement</c>) y el estado del envío (<c>sending</c>, <c>received</c>, <c>failed</c>) van como texto.
/// </summary>
public sealed record HelpdeskRequestResponse(Guid Id, string? TicketKey, string Type, string Title, DateTime CreatedAtUtc, string State)
{
    public override string ToString() => $"HelpdeskRequestResponse {{ Id = {Id}, TicketKey = {TicketKey}, State = {State}, Title = [REDACTED] }}";
}
