using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace ArquitecturaBase.Infrastructure.Messaging;

internal sealed partial class RabbitDelivery(DispatchStore store, IServiceScopeFactory scopes, ILogger<RabbitDelivery> logger)
{
    internal volatile bool HasFailures;

    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
    ];

    internal async Task ReceiveAsync(DispatchRoute route, string queue, IChannel channel, BasicDeliverEventArgs delivery,
        long sessionKey, SemaphoreSlim channelWrites, CancellationToken ct)
    {
        if (delivery.Body.Length != 16)
        {
            await store.RejectAsync(queue, ct);
            HasFailures = true;
            await AcknowledgeAsync(null);
            return;
        }

        var id = new Guid(delivery.Body.Span);
        var token = Guid.NewGuid();
        var entry = await store.ReserveAsync(queue, id, token, sessionKey, ct);
        if (entry?.Attempt == -1) HasFailures = true;
        if (entry?.AvailableUtc is { } available)
        {
            // Una entrega anterior quedó sin ACK o todavía no venció la alarma. Sigue siendo el mismo evento.
            await AcknowledgeAsync(new Publication(id, queue, available));
            return;
        }
        else if (entry?.Body is { } body)
        {
            NextDispatch? next;
            var attempt = 0;
            string? failure = null;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                next = await route.Invoke(scope.ServiceProvider, body, ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                var type = exception.GetType().Name;
                Failed(logger, id, type, entry.Attempt);
                if (entry.Attempt < Backoff.Length)
                {
                    next = new NextDispatch(body, Backoff[entry.Attempt]);
                    attempt = entry.Attempt + 1;
                }
                else
                {
                    next = null;
                    failure = type;
                }
            }

            await store.FinishAsync(id, token, next, attempt, failure, ct);
            if (failure is not null) HasFailures = true;
        }

        // Incluye la redelivery de un recibo ya cerrado. La continuación quedó en la transacción del recibo.
        await AcknowledgeAsync(null);

        async Task AcknowledgeAsync(Publication? repeat)
        {
            await channelWrites.WaitAsync(ct);
            try
            {
                if (repeat is not null)
                    await RabbitDispatch.PublishAsync(channel, store.Origin, repeat, ct);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
            }
            finally
            {
                channelWrites.Release();
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dispatch {Id} failed with {FailureType} at attempt {Attempt}")]
    private static partial void Failed(ILogger logger, Guid id, string failureType, int attempt);
}
