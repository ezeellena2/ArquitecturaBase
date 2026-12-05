using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Los topes de «Nuevo pedido», la versión y si la instalación clasifica los pedidos con su IA (fase 5).</summary>
public interface IHelpdeskLimitsService
{
    Task<Result<HelpdeskLimitsResponse>> GetAsync(CancellationToken cancellationToken);
}
