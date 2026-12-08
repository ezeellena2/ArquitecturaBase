using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Persistence.Repositories;

internal sealed class DeliveryRepository(ApplicationDbContext dbContext) : IDeliveryRepository
{
    public Task LockAsync(string channel, CancellationToken cancellationToken) => dbContext.AcquireAdvisoryLocksAsync([AdvisoryLockKeys.Delivery(channel)], cancellationToken);
    public Task LockRetentionAsync(CancellationToken cancellationToken) => dbContext.AcquireAdvisoryLocksAsync([AdvisoryLockKeys.DeliveryRetention], cancellationToken);
    public Task<QueuedDelivery?> GetNextAsync(string channel, IReadOnlyCollection<string> messageTypes, DateTime nowUtc, CancellationToken cancellationToken) =>
        dbContext.Set<QueuedDelivery>().Where(delivery => delivery.Channel == channel && delivery.ClaimedAtUtc == null && delivery.ExpiresAtUtc > nowUtc
                && (delivery.AvailableAtUtc == null || delivery.AvailableAtUtc <= nowUtc) && messageTypes.Contains(delivery.MessageType))
            .OrderBy(delivery => delivery.CreatedAtUtc).ThenBy(delivery => delivery.Id).FirstOrDefaultAsync(cancellationToken);
    public Task<QueuedDelivery?> GetAsync(Guid id, CancellationToken cancellationToken) => dbContext.Set<QueuedDelivery>().SingleOrDefaultAsync(delivery => delivery.Id == id, cancellationToken);
    public Task<int> DeleteExpiredAsync(DateTime nowUtc, int batchSize, CancellationToken cancellationToken)
    {
        var expiredIds = dbContext.Set<QueuedDelivery>()
            .Where(delivery => delivery.ExpiresAtUtc <= nowUtc)
            .OrderBy(delivery => delivery.ExpiresAtUtc)
            .ThenBy(delivery => delivery.Id)
            .Select(delivery => delivery.Id)
            .Take(batchSize);

        return dbContext.Set<QueuedDelivery>()
            .Where(delivery => expiredIds.Contains(delivery.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
    public void Remove(QueuedDelivery delivery) => dbContext.Remove(delivery);
}
