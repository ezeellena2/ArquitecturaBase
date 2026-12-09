using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;

/// <summary>
/// La constancia de un tercero guardada diez minutos en Redis, por conexión y CUIT, para que la vista previa de «¿La emito?»,
/// que se vuelve a pedir con cada cambio, «Completar con ARCA» y la emisión que sigue no vuelvan a ARCA. Pide una sesión
/// sólo cuando hace falta consultar el padrón. Cachea las respuestas con datos y conserva los errores del origen.
/// </summary>
public interface IArcaRegistryCache
{
    Task<Result<ArcaServiceReply<ArcaRegistryPerson>>> FindPersonAsync(Guid connectionId, string cuit, bool isBackground, CancellationToken cancellationToken);
}
