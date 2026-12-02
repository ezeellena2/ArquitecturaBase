using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>La fila de la consulta a Jira de la instalación.</summary>
public interface IHelpdeskSyncRepository
{
    /// <summary>
    /// La única fila, seguida y tomada hasta el fin de la transacción de quien llama: otra consulta, en este host o en otro,
    /// espera a que termine. Exige la transacción.
    /// </summary>
    Task<HelpdeskSync> GetLockedAsync(CancellationToken cancellationToken);
}
