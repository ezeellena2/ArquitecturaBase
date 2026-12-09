using System.ComponentModel.DataAnnotations;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Registry;

/// <summary>
/// El padrón de un tercero (<c>Arca:Registry</c>) aplica cupos independientes por minuto para las CUIT distintas de cada
/// persona y las llamadas SOAP de fondo de este host.
/// </summary>
public sealed class ArcaRegistryOptions
{
    [Range(1, 100000)] public int LookupsPerMinute { get; set; } = 6;
}
