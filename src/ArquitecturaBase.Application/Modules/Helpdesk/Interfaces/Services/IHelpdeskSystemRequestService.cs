using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// Los pedidos «Sistema» (fase 6, JT64): lo que hace el worker del módulo con cada falla que la app anotó como error. La primera vez
/// crea el pedido, dentro del tope del día; si ya existe, la cuenta, o lo reabre si volvió a pasar con el ticket resuelto.
/// </summary>
public interface IHelpdeskSystemRequestService
{
    /// <summary>
    /// Guarda la falla en un solo límite y, si creó el pedido o la respuesta que lo reabre, despierta al envío. Si otro host creó a la
    /// vez el pedido de la misma falla, lanza <see cref="Common.Exceptions.UniqueConstraintViolationException"/>: quien lo corre lo
    /// vuelve a llamar en un scope nuevo, y entonces ya existe.
    /// </summary>
    Task<Result> RecordAsync(HelpdeskFailure failure, CancellationToken cancellationToken);
}
