namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;

/// <summary>
/// El padrón limita las CUIT distintas por persona y las llamadas SOAP de fondo por host durante el último minuto.
/// Cada cupo usa <c>Arca:Registry:LookupsPerMinute</c>.
/// </summary>
public interface IArcaRegistryQuota
{
    /// <summary>Registra una consulta de la persona. Las consultas sin operador se limitan en el acceso SOAP.</summary>
    bool Admit(Guid? operatorId, string cuit);

    /// <summary>Toma un turno SOAP de fondo o devuelve la hora UTC del próximo turno disponible.</summary>
    DateTime? AdmitBackgroundLookup();
}
