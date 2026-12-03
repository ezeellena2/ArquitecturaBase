using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Borra de la app un pedido cerrado en Jira, junto con sus respuestas, comentarios, adjuntos y archivos.</summary>
public interface IHelpdeskRequestDeleteService
{
    Task<Result> DeleteAsync(Guid requestId, CancellationToken cancellationToken);
}
