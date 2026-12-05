using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Las capturas y el video de un pedido, que se sirven desde el almacenamiento privado.</summary>
public interface IHelpdeskCaptureService
{
    /// <summary>El contenido de una captura o del video del pedido, con la regla de quién lo ve del detalle; abrirla no borra lo nuevo.</summary>
    Task<Result<HelpdeskCaptureFileResponse>> OpenAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken);
}
