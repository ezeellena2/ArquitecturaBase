using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Los pedidos al soporte de quien está en la sesión.</summary>
public interface IHelpdeskRequestService
{
    /// <summary>
    /// Guarda el pedido con sus capturas, despierta al worker del envío y espera unos segundos a que deje de estar
    /// «Enviando»: responde «Recibido» con la clave si Jira contestó a tiempo, o «Enviando».
    /// </summary>
    Task<Result<HelpdeskRequestResponse>> CreateAsync(CreateHelpdeskRequestRequest request, CancellationToken cancellationToken);

    /// <summary>Los topes de «Nuevo pedido» y la versión.</summary>
    Task<Result<HelpdeskLimitsResponse>> GetLimitsAsync(CancellationToken cancellationToken);
}
