using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

public interface IHelpdeskSyncReader
{
    Task<HelpdeskSyncStatusRow> FindStatusAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Si hay un pedido abierto o en plazo de confirmación para la consulta programada; con <paramref name="activeSinceUtc"/>, sólo
    /// uno enviado o cambiado desde entonces (M1).
    /// </summary>
    Task<bool> ExistsScheduledTicketsAsync(DateTime confirmationCutoffUtc, DateTime? activeSinceUtc, CancellationToken cancellationToken);
}
