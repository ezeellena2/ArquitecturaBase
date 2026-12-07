namespace ArquitecturaBase.Application.Interfaces.Persistence;

/// <summary>ADR 0039 (MW3): observa cuándo puede salir la próxima entrega pendiente de un canal, sin reservar ni guardar.</summary>
public interface IDeliveryReader
{
    Task<DateTime?> FindNextAvailableAtAsync(
        string channel,
        IReadOnlyCollection<string> messageTypes,
        DateTime nowUtc,
        CancellationToken cancellationToken);
}
