using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>Emite el permiso de un solo uso para subir un video directo al Storage de la instalación (JT34).</summary>
public interface IHelpdeskVideoUploadService
{
    Task<Result<HelpdeskVideoUploadGrantResponse>> CreateAsync(CancellationToken cancellationToken);
}
