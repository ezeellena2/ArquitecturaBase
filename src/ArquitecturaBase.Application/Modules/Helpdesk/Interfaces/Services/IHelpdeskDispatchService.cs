using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// El envío de los pedidos a Jira sin duplicar (ADR 0018), en tres pasos que el worker corre cada uno en un scope nuevo,
/// como los de ARCA y Formularios: la reserva, el efecto (sin transacción durante el HTTP) y la confirmación, que vale sólo
/// con la reserva propia.
/// </summary>
public interface IHelpdeskDispatchService
{
    /// <summary>Los pedidos a los que les toca un intento, o cuya reserva venció; ninguno con la conexión apagada.</summary>
    Task<IReadOnlyList<Guid>> ListDueIdsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reserva el pedido con un dueño nuevo si le toca y nadie más lo tiene; null si no. Una reserva vencida la registra como
    /// un intento y no lo toma: se guarda aunque no lo reserve.
    /// </summary>
    Task<HelpdeskDispatchWorkResponse?> ReserveAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Reserva el pedido cuando acaba de llegar el aviso de su clasificación con IA terminada.</summary>
    Task<HelpdeskDispatchWorkResponse?> ReserveAsync(Guid requestId, bool classificationCompleted, CancellationToken cancellationToken);

    /// <summary>
    /// Busca (si el intento anterior quedó incierto) o crea el ticket, guarda su clave apenas existe y sube las capturas que
    /// faltan. No guarda el resultado: eso es <see cref="CompleteAsync"/>.
    /// </summary>
    Task<HelpdeskSendResponse> SendAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken);

    /// <summary>Guarda el resultado del efecto si la reserva sigue siendo de <c>work.Owner</c>; si no, no cambia nada.</summary>
    Task<Result> CompleteAsync(HelpdeskDispatchWorkResponse work, HelpdeskSendResponse sent, CancellationToken cancellationToken);
}
