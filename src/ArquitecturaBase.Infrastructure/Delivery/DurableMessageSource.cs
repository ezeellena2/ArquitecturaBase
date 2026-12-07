using ArquitecturaBase.Application.Interfaces.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Delivery;

/// <summary>N5: what became of a message the processor put back to wait for its next attempt.</summary>
internal enum DeliveryRetry
{
    /// <summary>It waits in the queue for its next attempt.</summary>
    Waits,

    /// <summary>Its next attempt would come after its expiry: it was completed without going out.</summary>
    Expired,

    /// <summary>Putting it back failed (the database, or the bounded token): it stays claimed and is never sent again.</summary>
    NotReturned,
}

internal sealed record ClaimedDelivery<T>(Guid Id, T Message, int SendFailures);

internal interface IDurableDeliverySource<T>
{
    Task<ClaimedDelivery<T>?> ClaimNextAsync(CancellationToken cancellationToken);
    Task CompleteAsync(Guid id, CancellationToken cancellationToken);
    Task ReleaseAsync(Guid id, CancellationToken cancellationToken);
    Task<DeliveryRetry> RetryLaterAsync(Guid id, TimeSpan firstWait, TimeSpan longestWait, CancellationToken cancellationToken);
    Task<DeliveryRetry> RetryAfterAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken);
    Task<DeliveryRetry> DeferAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken);
}

internal abstract partial class DurableMessageSource<T>(
    IServiceScopeFactory scopeFactory,
    IDataProtectionProvider protection,
    ILogger logger)
    : IDurableDeliverySource<T>
{
    protected abstract string Channel { get; }

    /// <summary>N27 and H25: the message types this version reads; it claims no other.</summary>
    protected abstract IReadOnlyCollection<string> MessageTypes { get; }

    protected abstract T Deserialize(string messageType, string payload);

    /// <summary>H3: the message with the expiry its row keeps, for a channel whose messages carry it.</summary>
    protected virtual T WithExpiry(T message, DateTime? expiresAtUtc) => message;

    public async Task<ClaimedDelivery<T>?> ClaimNextAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>()
                .ClaimNextAsync(Channel, MessageTypes, cancellationToken);
            if (result.Value is not { } delivery)
            {
                return null;
            }

            // Claim is committed before decryption and sending. A crash leaves it claimed, never automatically resent.
            try
            {
                var payload = protection.CreateProtector("ArquitecturaBase.Delivery.v1", Channel, delivery.MessageType)
                    .Unprotect(delivery.ProtectedPayload);
                var message = WithExpiry(Deserialize(delivery.MessageType, payload), delivery.ExpiresAtUtc);
                return new ClaimedDelivery<T>(delivery.Id, message, delivery.SendFailures);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // N27 and H25: what this copy cannot read is left for another copy with a 30 s wait, and the next ready row is tried.
                LogReadFailure(logger, exception.GetType().Name);
                await LeaveForAnotherCopyAsync(delivery.Id);
            }
        }

        return null;
    }

    public async Task CompleteAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>().CompleteAsync(id, cancellationToken);
        }
        catch (Exception exception)
        {
            // A completed external send must not be repeated if recording completion fails.
            LogReadFailure(logger, exception.GetType().Name);
        }
    }

    public async Task ReleaseAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>().ReleaseAsync(id, cancellationToken);
        }
        catch (Exception exception)
        {
            // Not given back, it stays claimed and expires, as a crash leaves it.
            LogReadFailure(logger, exception.GetType().Name);
        }
    }

    public async Task<DeliveryRetry> RetryLaterAsync(
        Guid id, TimeSpan firstWait, TimeSpan longestWait, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>()
                .RetryLaterAsync(id, firstWait, longestWait, cancellationToken);
            if (result.IsFailure) return DeliveryRetry.NotReturned;
            return result.Value ? DeliveryRetry.Waits : DeliveryRetry.Expired;
        }
        catch (Exception exception)
        {
            LogReadFailure(logger, exception.GetType().Name);
            return DeliveryRetry.NotReturned;
        }
    }

    public async Task<DeliveryRetry> RetryAfterAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>()
                .RetryAfterAsync(id, wait, cancellationToken);
            if (result.IsFailure) return DeliveryRetry.NotReturned;
            return result.Value ? DeliveryRetry.Waits : DeliveryRetry.Expired;
        }
        catch (Exception exception)
        {
            LogReadFailure(logger, exception.GetType().Name);
            return DeliveryRetry.NotReturned;
        }
    }

    public async Task<DeliveryRetry> DeferAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>()
                .DeferAsync(id, wait, cancellationToken);
            if (result.IsFailure) return DeliveryRetry.NotReturned;
            return result.Value ? DeliveryRetry.Waits : DeliveryRetry.Expired;
        }
        catch (Exception exception)
        {
            LogReadFailure(logger, exception.GetType().Name);
            return DeliveryRetry.NotReturned;
        }
    }

    private async Task LeaveForAnotherCopyAsync(Guid id)
    {
        try
        {
            using var bounded = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>().LeaveForAnotherCopyAsync(id, bounded.Token);
        }
        catch (Exception exception)
        {
            // Not left, it stays claimed and expires, as a crash leaves it.
            LogReadFailure(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The durable delivery queue operation failed with {ExceptionType}")]
    private static partial void LogReadFailure(ILogger logger, string exceptionType);
}
