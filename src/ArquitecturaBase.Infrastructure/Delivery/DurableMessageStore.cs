using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Delivery;

/// <summary>Enlists an encrypted delivery in the caller's context, without saving or sending.</summary>
internal sealed class DurableMessageStore(ApplicationDbContext dbContext, IDataProtectionProvider protection, TimeProvider timeProvider)
{
    public async ValueTask<bool> TryEnqueueAsync(
        string channel,
        int capacity,
        string messageType,
        string payload,
        DateTime? expiresAtUtc,
        CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        await dbContext.AcquireAdvisoryLocksAsync([AdvisoryLockKeys.Delivery(channel)], cancellationToken);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var pending = await dbContext.Set<QueuedDelivery>().CountAsync(
            delivery => delivery.Channel == channel && delivery.ClaimedAtUtc == null && delivery.ExpiresAtUtc > nowUtc,
            cancellationToken);
        pending += dbContext.ChangeTracker.Entries<QueuedDelivery>().Count(entry => entry.State == EntityState.Added && entry.Entity.Channel == channel);
        if (pending >= capacity || expiresAtUtc <= nowUtc) return false;
        var encrypted = protection.CreateProtector("ArquitecturaBase.Delivery.v1", channel, messageType).Protect(payload);
        dbContext.Add(QueuedDelivery.Create(channel, messageType, encrypted, nowUtc, expiresAtUtc ?? nowUtc + QueuedDelivery.DefaultLifetime));
        return true;
    }
}
