using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Application.Models.Settings;

namespace ArquitecturaBase.Application.Interfaces.Persistence;

/// <summary>
/// Modo de registro, presentación y marca a partir de la misma instantánea en el caché compartido.
/// La descarta <see cref="Integrations.Caching.ISystemSettingsCache"/> después del commit. Si Redis no responde,
/// las lecturas van a la base sin cachear.
/// </summary>
public interface ISystemSettingsReader
{
    /// <summary>
    /// El modo de registro, cacheado. Sin la fila de ajustes no devuelve null ni lanza: devuelve InviteOnly, que es el
    /// modo cerrado.
    /// </summary>
    Task<RegistrationMode> FindRegistrationModeAsync(CancellationToken cancellationToken);
    Task<SystemPresentationResponse> FindPresentationAsync(CancellationToken cancellationToken);

    /// <summary>
    /// RC6-B: el nombre de la aplicación, el del remitente y el logo de los correos, cacheados como la presentación: los lee
    /// cada correo, cada invitación y cada PDF. Sin la fila de ajustes, los iniciales.
    /// </summary>
    Task<SystemBrandingResponse> FindBrandingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// EC-1: la clave privada, el tipo MIME y la versión de la imagen de marca actual desde el mismo caché de marca (o de la
    /// base si Redis no responde), o <see langword="null"/> si no hay una cargada.
    /// </summary>
    Task<BrandImageMetadataRow?> FindBrandImageAsync(BrandImageKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// RC1-A: los plazos de los datos del ingreso, de la base y sin caché: la retención los lee en cada corrida. Sin la fila
    /// de ajustes, los iniciales.
    /// </summary>
    Task<IdentityRetentionResponse> FindIdentityRetentionAsync(CancellationToken cancellationToken);
}
