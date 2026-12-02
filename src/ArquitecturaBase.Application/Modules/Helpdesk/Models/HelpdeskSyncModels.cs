using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Una consulta a Jira que empezó: cuándo (con ese instante se guarda o se anota el fallo) y cuántos minutos mirar para atrás,
/// o null la primera vez, que mira todos los tickets.
/// </summary>
public sealed record HelpdeskSyncQueryResponse(DateTime StartedAtUtc, int? Minutes);

/// <summary>
/// Un ticket que cambió, como lo trajo Jira: su clave, la categoría de su estado y sus comentarios para la persona. El
/// <see cref="ToString"/> no muestra los textos.
/// </summary>
public sealed record HelpdeskSyncedTicketResponse(string Key, HelpdeskTicketStatus Status, IReadOnlyList<HelpdeskSupportCommentContent> Comments)
{
    public override string ToString() => $"HelpdeskSyncedTicketResponse {{ Key = {Key}, Status = {Status}, Comments = {Comments.Count} }}";
}
