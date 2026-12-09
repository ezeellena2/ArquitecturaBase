namespace ArquitecturaBase.Application.Interfaces.Integrations.Caching;

/// <summary>
/// El caché de los ajustes que lee <see cref="Persistence.ISystemSettingsReader"/>. Está aparte del lector porque
/// descartarlo no es leer: lo llama el servicio que guarda los ajustes, después del commit y solo si se confirmó.
/// </summary>
public interface ISystemSettingsCache
{
    /// <summary>Descarta la instantánea aunque el pedido termine. Si Redis no responde, la entrada vence con su TTL.</summary>
    Task InvalidateAsync(CancellationToken cancellationToken);
}
