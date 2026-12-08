using System.Threading.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Infrastructure.Delivery;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// Productive instances enlist encrypted module content and publish <see cref="WhatsAppAccessPending"/> in the caller transaction
/// (ADR 0015, ADR 0039). The two-argument constructor keeps a bounded memory channel only for isolated capacity tests.
/// </summary>
internal sealed partial class WhatsAppSendQueue : IWhatsAppSendQueue
{
    private readonly Channel<WhatsAppOutboundMessage> _channel;
    private readonly ILogger<WhatsAppSendQueue> _logger;
    private readonly int _capacity;
    private readonly DurableMessageStore? _store;
    private readonly IMessageOutbox? _outbox;

    public WhatsAppSendQueue(
        IOptions<WhatsAppOptions> options,
        ILogger<WhatsAppSendQueue> logger,
        DurableMessageStore store,
        IMessageOutbox outbox)
        : this(options, logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(outbox);
        _store = store;
        _outbox = outbox;
    }

    public WhatsAppSendQueue(IOptions<WhatsAppOptions> options, ILogger<WhatsAppSendQueue> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _logger = logger;
        _capacity = options.Value.QueueCapacity;

        // Con Wait, TryWrite devuelve false si la cola está llena (DropWrite descartaría sin avisar).
        _channel = Channel.CreateBounded<WhatsAppOutboundMessage>(
            new BoundedChannelOptions(_capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    }

    public async ValueTask<bool> TryEnqueueAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (_store is null)
        {
            if (_channel.Writer.TryWrite(message))
            {
                return true;
            }
        }
        else if (await _store.TryEnqueueAsync(
            IWhatsAppAccessRoundService.Channel,
            _capacity,
            message.GetType().Name,
            WhatsAppQueuedMessageCodec.Serialize(message),
            message.ExpiresAtUtc,
            cancellationToken))
        {
            _outbox!.Publish(new WhatsAppAccessPending());
            return true;
        }

        LogQueueFull(_logger, _capacity);

        return false;
    }

    // Sin el destinatario ni el contenido, que puede llevar un código o un enlace.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp queue is full (capacity {Capacity}); the message was not queued")]
    private static partial void LogQueueFull(ILogger logger, int capacity);
}
