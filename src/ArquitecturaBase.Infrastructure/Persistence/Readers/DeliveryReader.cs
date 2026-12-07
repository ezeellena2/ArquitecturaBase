using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Delivery;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Persistence.Readers;

/// <summary>ADR 0039 (MW3): la próxima entrega sin reservar y vigente de un canal, para decidir otra vuelta o el barrido al arrancar.</summary>
internal sealed class DeliveryReader(ApplicationDbContext dbContext) : IDeliveryReader
{
    public async Task<DateTime?> FindNextAvailableAtAsync(
        string channel,
        IReadOnlyCollection<string> messageTypes,
        DateTime nowUtc,
        CancellationToken cancellationToken) =>
        await dbContext.Set<QueuedDelivery>().AsNoTracking()
            .Where(delivery => delivery.Channel == channel
                && delivery.ClaimedAtUtc == null
                && delivery.ExpiresAtUtc > nowUtc
                && messageTypes.Contains(delivery.MessageType))
            .MinAsync(delivery => (DateTime?)(delivery.AvailableAtUtc ?? delivery.CreatedAtUtc), cancellationToken);
}
