using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// Los límites de la clasificación con IA antes del alta (fase 5), cada uno en su método porque cada método público abre uno
/// solo (ADR 0001). Los corre <see cref="IHelpdeskClassificationService"/>, con la IA y Jira entre uno y otro, sin transacción.
/// Cada uno guarda sólo si la reserva del pedido sigue siendo de <c>work.Owner</c>; si no, <c>Helpdesk.Request.Reserved</c>.
/// </summary>
public interface IHelpdeskClassificationSteps
{
    /// <summary>Guarda el pedido «sin clasificar» por <paramref name="reason"/> y devuelve la clasificación de su ticket.</summary>
    Task<Result<HelpdeskClassificationStepResponse>> MarkUnclassifiedAsync(HelpdeskDispatchWorkResponse work, HelpdeskUnclassifiedReason reason,
        CancellationToken cancellationToken);

    /// <summary>
    /// Guarda la clasificación «pedida», con un id de operación nuevo y las opciones de Jira, y devuelve la operación armada con lo
    /// guardado, para pedirla después del límite. Si las opciones solas no entran en el pedido al motor, lo guarda «sin
    /// clasificar (las opciones no entran)» en el mismo límite y devuelve esa clasificación, sin operación y con cuánto ocupan.
    /// </summary>
    Task<Result<HelpdeskClassificationStepResponse>> RequestAsync(HelpdeskDispatchWorkResponse work, HelpdeskClassificationOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Guarda lo que propuso la IA y devuelve la clasificación del ticket; una propuesta que el pedido no acepta (fuera de las
    /// opciones guardadas, o un motivo inválido), o ninguna, lo deja «sin clasificar (la IA no pudo)».
    /// </summary>
    Task<Result<HelpdeskClassificationStepResponse>> ClassifyAsync(HelpdeskDispatchWorkResponse work, HelpdeskClassificationProposalPayload? proposal,
        CancellationToken cancellationToken);
}
