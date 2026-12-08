namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>
/// Lee cuándo vence el próximo intento de un pedido o respuesta pendiente de Soporte (incluido el minuto de espera máxima de una
/// clasificación pedida a la IA), para programar en Wolverine sin sondeos de espera fija (MW5, ADR 0039).
/// </summary>
public interface IHelpdeskDispatchQueueReader
{
    Task<DateTime?> FindNextDueAtAsync(TimeSpan classificationWait, CancellationToken cancellationToken);
}
