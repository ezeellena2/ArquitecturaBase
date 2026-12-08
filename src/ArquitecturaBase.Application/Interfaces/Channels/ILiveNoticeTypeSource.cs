namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Tipos de aviso en vivo aportados por un módulo opcional (ADR 0043). Cada clave tiene la forma <c>&lt;prefijo&gt;.&lt;nombre&gt;</c>
/// y declara los códigos de permiso de <see cref="Integrations.Identity.IPermissionCatalog"/> que habilitan a recibirlo
/// (alcanza con tener cualquiera de ellos; vacío cuando el tipo se entrega sólo a cuentas explícitas).
/// </summary>
public interface ILiveNoticeTypeSource
{
    IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions { get; }
}
