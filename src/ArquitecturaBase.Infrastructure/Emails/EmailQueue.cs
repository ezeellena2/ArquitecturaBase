using System.Threading.Channels;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Infrastructure.Delivery;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Emails;

/// <summary>
/// Productive instances enlist encrypted email content and publish <see cref="EmailDeliveryPending"/> in the caller transaction
/// (ADR 0015, ADR 0039). The two-argument constructor keeps a bounded memory channel only for isolated capacity tests.
/// </summary>
internal sealed partial class EmailQueue : IEmailQueue
{
    private readonly Channel<EmailMessage> _channel;
    private readonly ILogger<EmailQueue> _logger;
    private readonly int _capacity;
    private readonly DurableMessageStore? _store;
    private readonly IMessageOutbox? _outbox;

    public EmailQueue(IOptions<EmailOptions> options, ILogger<EmailQueue> logger, DurableMessageStore store, IMessageOutbox outbox)
        : this(options, logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(outbox);
        _store = store;
        _outbox = outbox;
    }

    public EmailQueue(IOptions<EmailOptions> options, ILogger<EmailQueue> logger)
    {
        ArgumentNullException.ThrowIfNull(options);

        _logger = logger;
        _capacity = options.Value.QueueCapacity;

        // Con Wait, TryWrite devuelve false si la cola está llena (DropWrite descartaría sin avisar).
        _channel = Channel.CreateBounded<EmailMessage>(
            new BoundedChannelOptions(_capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    }

    public async ValueTask<bool> TryEnqueueAsync(EmailMessage message, CancellationToken cancellationToken)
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
            IEmailDeliveryRoundService.Channel,
            _capacity,
            nameof(EmailMessage),
            JsonSerializer.Serialize(message),
            message.ExpiresAtUtc,
            cancellationToken))
        {
            _outbox!.Publish(new EmailDeliveryPending());
            return true;
        }

        // O3: also a code that the durable queue does not take leaves its trace, with the id of the email.
        LogNotQueued(_logger, message.Id, _capacity);

        return false;
    }

    public IAsyncEnumerable<EmailMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    // Sin el destinatario ni el contenido, que lleva el código.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The email {EmailId} was not queued: the queue is full (capacity {Capacity}) or the email already expired")]
    private static partial void LogNotQueued(ILogger logger, Guid emailId, int capacity);
}
