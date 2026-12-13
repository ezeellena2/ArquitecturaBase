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
public sealed record HelpdeskSyncedTicketResponse(string Key, HelpdeskTicketStatus Status, IReadOnlyList<HelpdeskSupportCommentContent> Comments,
    DateTime? StatusCategoryChangedAtUtc = null)
{
    public override string ToString() => $"HelpdeskSyncedTicketResponse {{ Key = {Key}, Status = {Status}, Comments = {Comments.Count} }}";
}

/// <summary>
/// El pedido «Sistema» cuyo ticket la consulta puntual pregunta a Jira cuando vuelve su falla (fase 6): su id y la clave del ticket.
/// </summary>
public sealed record HelpdeskSystemTicketCheckResponse(Guid RequestId, string TicketKey);

/// <summary>
/// Lo mínimo de un pedido para decidir si la consulta puntual pregunta por su ticket en Jira: de quién es, su estado y si quien
/// consulta lo sigue, para la regla de <c>HelpdeskAccessPolicy</c>.
/// </summary>
public sealed record HelpdeskRequestSyncTargetRow(
    Guid? RequesterUserId,
    string? TicketKey,
    HelpdeskRequestState State,
    HelpdeskTicketStatus? TicketStatus,
    bool IsFollowing,
    DateTime? ClosedAtUtc = null,
    DateTime? TicketCheckedAtUtc = null);

public sealed record HelpdeskSyncStatusRow(long SyncRevision, Guid? PendingRequestId, DateTime? RequestedAtUtc, bool LastQueryFailed,
    DateTime? QueriedAtUtc = null);

public sealed record HelpdeskRefreshResponse(long SyncRevision, bool Syncing, bool LastSyncFailed);

public sealed record HelpdeskSyncPending(Guid MessageId, Guid? RequestId, Guid? ActorUserId);

public static class HelpdeskLiveNotices
{
    public const string Sync = "helpdesk.sync";
}
