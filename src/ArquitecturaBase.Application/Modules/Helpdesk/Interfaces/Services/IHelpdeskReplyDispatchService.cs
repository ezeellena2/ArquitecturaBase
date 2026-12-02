using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// El envío de las respuestas a Jira como comentarios, sin duplicar (ADR 0018) y en los mismos tres pasos que el de los
/// pedidos: la reserva, el efecto (sin transacción durante el HTTP) y la confirmación.
/// </summary>
public interface IHelpdeskReplyDispatchService
{
    /// <summary>Las respuestas a las que les toca un intento, o cuya reserva venció; ninguna con la conexión apagada.</summary>
    Task<IReadOnlyList<Guid>> ListDueIdsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reserva la respuesta con un dueño nuevo si le toca y nadie más la tiene; null si no. Una reserva vencida la registra como
    /// un intento y no la toma: se guarda aunque no la reserve.
    /// </summary>
    Task<HelpdeskReplyWorkResponse?> ReserveAsync(Guid replyId, CancellationToken cancellationToken);

    /// <summary>
    /// Busca la marca (si el intento anterior quedó incierto) o crea el comentario. No guarda el resultado: eso es
    /// <see cref="CompleteAsync"/>.
    /// </summary>
    Task<HelpdeskReplySendResponse> SendAsync(HelpdeskReplyWorkResponse work, CancellationToken cancellationToken);

    /// <summary>
    /// Guarda el id del comentario entregado aunque la reserva ya no sea de <c>work.Owner</c> (el comentario existe); un fallo
    /// o un resultado incierto sólo cuentan con la reserva propia.
    /// </summary>
    Task<Result> CompleteAsync(HelpdeskReplyWorkResponse work, HelpdeskReplySendResponse sent, CancellationToken cancellationToken);
}
