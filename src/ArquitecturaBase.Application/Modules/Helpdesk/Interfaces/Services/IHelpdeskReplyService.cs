using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>La respuesta de quien pidió a lo que le contestó el soporte en su pedido.</summary>
public interface IHelpdeskReplyService
{
    /// <summary>
    /// Guarda la respuesta «Enviando» al pedido de quien está en la sesión (el de otra persona no existe: 404; sin ticket
    /// todavía, 409) y despierta al worker, que la manda a Jira como comentario.
    /// </summary>
    Task<Result<HelpdeskMessageResponse>> CreateAsync(Guid requestId, ReplyToHelpdeskRequestRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Contesta «¿Se arregló?» (fase 6): un pedido que quien está en la sesión no puede ver no existe (404); si no le corresponde
    /// la pregunta, con los días de Configuración › Soporte, 409 <c>Helpdesk.Request.ConfirmationNotDue</c>. Guarda la respuesta
    /// «Enviando» (<c>fixed</c> o <c>stillHappening</c>, que reabre el ticket) y despierta al worker.
    /// </summary>
    Task<Result<HelpdeskMessageResponse>> ConfirmAsync(Guid requestId, ConfirmHelpdeskRequestRequest request, CancellationToken cancellationToken);
}
