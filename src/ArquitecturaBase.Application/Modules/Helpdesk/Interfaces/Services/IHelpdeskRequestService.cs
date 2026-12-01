using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Los pedidos al soporte de quien está en la sesión.</summary>
public interface IHelpdeskRequestService
{
    /// <summary>
    /// Guarda el pedido con sus capturas, despierta al worker del envío y espera unos segundos la clave del ticket: responde
    /// con ella si llegó, o «Enviando».
    /// </summary>
    Task<Result<HelpdeskRequestResponse>> CreateAsync(CreateHelpdeskRequestRequest request, CancellationToken cancellationToken);

    /// <summary>Los topes del diálogo y la versión.</summary>
    Result<HelpdeskLimitsResponse> GetLimits();
}
