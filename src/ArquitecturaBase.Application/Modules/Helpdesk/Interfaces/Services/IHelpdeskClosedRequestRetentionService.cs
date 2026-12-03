using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Un lote de la pasada diaria que borra de la app los pedidos cerrados vencidos (JT37).</summary>
public interface IHelpdeskClosedRequestRetentionService
{
    /// <summary>Borra hasta un lote de pedidos cerrados vencidos; devuelve <c>true</c> si el lote salió lleno y puede quedar otro.</summary>
    Task<Result<bool>> PurgeBatchAsync(CancellationToken cancellationToken);
}
