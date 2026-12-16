using Microsoft.Extensions.Configuration;
using System.Text;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>Un publicador por base. Todas las réplicas pueden consumir. La sesión LISTEN no integra el pool de EF.</summary>
internal sealed partial class RabbitDispatch(
    DispatchStore store, RabbitDelivery receiver, ConnectionFactory factory, ILogger<RabbitDispatch> logger,
    IEnumerable<IDispatchSignalReceiver> receivers, IConfiguration configuration)
    : BackgroundService, IHealthCheck
{
    private readonly bool _localBroker = configuration.GetValue<bool>("Messaging:LocalBroker");
    private volatile bool _subscribedOnce;
    private volatile bool _connected;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = store.Listener();
        await connection.OpenAsync(cancellationToken);
        await using var bind = new NpgsqlCommand("SELECT dispatch.bind($1)", connection);
        bind.Parameters.AddWithValue(store.Origin);
        if (await bind.ExecuteScalarAsync(cancellationToken) is not true)
            throw new InvalidOperationException("Check Messaging:Origin and drain previous deliveries and dead letters before cutover.");
        await base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        ReconnectAsync(RunAsync, stoppingToken);

    private async Task ReconnectAsync(Func<CancellationTokenSource, Task> run, CancellationToken stoppingToken, bool localTransport = false)
    {
        var seconds = 1;
        var connectionFailures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                await run(session);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // El supervisor reinicia el nodo privado en paralelo. Acotar sólo la espera de AMQP
                // durante el primer minuto, sin acelerar reintentos de PostgreSQL ni de suscripciones.
                if (localTransport && exception is BrokerUnreachableException && ++connectionFailures <= 30)
                    seconds = Math.Min(seconds, 2);
                Disconnected(logger, exception.GetType().Name);
            }
            finally
            {
                if (_connected)
                {
                    seconds = 1;
                    connectionFailures = 0;
                }
                _connected = false;
            }

            await DispatchReconnect.WaitAsync(seconds, stoppingToken);
            seconds = Math.Min(seconds * 2, 60);
        }
    }

    private async Task RunAsync(CancellationTokenSource session)
    {
        var ct = session.Token;
        // LISTEN debe poder recibir aun cuando la otra sesión espere el lock del publicador.
        // Dejar una sesión suscripta dentro de pg_advisory_lock retiene la cola global de NOTIFY.
        await using var alerts = store.Listener();
        await alerts.OpenAsync(ct);
        alerts.Notification += (_, signal) =>
        {
            if (signal.Channel == "dispatch_failure") receiver.HasFailures = true;
            else foreach (var observer in receivers) observer.Receive(signal.Payload);
        };
        await using var faults = new NpgsqlCommand("LISTEN dispatch_failure; LISTEN dispatch_change", alerts);
        await faults.ExecuteNonQueryAsync(ct);
        receiver.HasFailures = await store.HasFailuresAsync(ct);

        // Una caída de AMQP no interrumpe las cancelaciones ni obliga a consultar el estado de fallas.
        foreach (var observer in receivers) observer.Resync();
        var monitoring = MonitorChangesAsync(alerts, ct);
        var transport = ReconnectAsync(RunTransportAsync, ct, localTransport: _localBroker);
        await Task.WhenAny(monitoring, transport);
        await session.CancelAsync();
        await Task.WhenAll(monitoring, transport);
    }

    private static async Task MonitorChangesAsync(NpgsqlConnection alerts, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
            await alerts.WaitAsync(ct);
    }

    private async Task RunTransportAsync(CancellationTokenSource session)
    {
        var ct = session.Token;
        await using var broker = await factory.CreateConnectionAsync(ct);
        if (broker.ServerProperties?["version"] is not byte[] version ||
            !Version.TryParse(Encoding.UTF8.GetString(version).Split('-')[0], out var current) || current < new Version(4, 4))
            throw new NotSupportedException("Scheduled delivery requires RabbitMQ 4.4 or later.");
        broker.ConnectionShutdownAsync += (_, _) => session.CancelAsync();
        await using var connection = store.Listener();
        await connection.OpenAsync(ct);
        var sessionKey = await connection.RegisterReceiverAsync(ct);
        var notified = false;
        connection.Notification += (_, _) => notified = true;
        await using var publisher = await broker.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        publisher.ChannelShutdownAsync += (_, _) => session.CancelAsync();
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in store.Routes.Where(r => r.Consume))
        {
            // Independent partitions have separate channels. Bound setup work even on a fresh broker.
            // Only advertise readiness after every consumer is attached.
            foreach (var batch in Enumerable.Range(0, route.Partitions).Select(route.Queue).Chunk(8))
            {
                ct.ThrowIfCancellationRequested();
                await Task.WhenAll(batch.Select(queue => SubscribeAsync(broker, route, queue, sessionKey, session)));
                declared.UnionWith(batch);
            }
        }

        _connected = true;
        _subscribedOnce = true;
        // El segundo host queda bloqueado en PostgreSQL hasta que se libera la sesión del primero.
        await connection.TakeLeadershipAsync(AdvisoryLockKeys.DispatchPublisher, ct);
        await using var listen = new NpgsqlCommand("LISTEN dispatch_ready", connection);
        await listen.ExecuteNonQueryAsync(ct);
        await using var recover = new NpgsqlCommand("SELECT dispatch.recover()", connection);
        await recover.ExecuteNonQueryAsync(ct);

        while (!ct.IsCancellationRequested)
        {
            notified = false;
            var page = await store.PendingAsync(connection, ct);
            foreach (var item in page)
            {
                if (declared.Add(item.Queue))
                    await DeclareAsync(publisher, Address(store.Origin, item.Queue), ct);
                await PublishAsync(publisher, store.Origin, item, ct);
                await DispatchStore.ConfirmAsync(connection, item.Id, ct);
            }

            // Npgsql también puede entregar la notificación dentro del SELECT o de una confirmación.
            if (page.Count == 0 && !notified)
                await connection.WaitAsync(ct);
        }
    }

    private async Task SubscribeAsync(IConnection broker, DispatchRoute route, string queue, long sessionKey,
        CancellationTokenSource session)
    {
        var ct = session.Token;
        var capacity = checked((ushort)route.Capacity);
        var channel = await broker.CreateChannelAsync(new CreateChannelOptions(true, true, consumerDispatchConcurrency: capacity), ct);
        channel.ChannelShutdownAsync += (_, _) => session.CancelAsync();
        var address = Address(store.Origin, queue);
        await DeclareAsync(channel, address, ct);
        await channel.BasicQosAsync(0, capacity, global: false, ct);
        var consumer = new AsyncEventingBasicConsumer(channel);
        var channelWrites = new SemaphoreSlim(1, 1);
        consumer.UnregisteredAsync += (_, _) => session.CancelAsync();
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                await receiver.ReceiveAsync(route, queue, channel, delivery, sessionKey, channelWrites, ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                Disconnected(logger, exception.GetType().Name);
                await session.CancelAsync();
            }
        };
        await channel.BasicConsumeAsync(address, autoAck: false, consumer, ct);
    }

    private static string Address(Guid origin, string queue) => $"ab.{origin:N}.v1.{queue}";

    private static Task<QueueDeclareOk> DeclareAsync(IChannel channel, string address, CancellationToken ct) =>
        channel.QueueDeclareAsync(address, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-single-active-consumer"] = true,
                ["x-delivery-limit"] = -1,
            }, cancellationToken: ct);

    internal static async Task PublishAsync(IChannel channel, Guid origin, Publication item, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            MessageId = item.Id.ToString("N"),
            Headers = new Dictionary<string, object?>
            {
                ["x-opt-delivery-time"] = new DateTimeOffset(item.DueUtc).ToUnixTimeMilliseconds(),
            },
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        await channel.BasicPublishAsync("", Address(origin, item.Queue), mandatory: true, properties,
            item.Id.ToByteArray(), deadline.Token);
    }

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        // La revisión anterior sigue recibiendo tráfico hasta que esta tenga consumidores.
        // Después de arrancar, una caída conserva la entrada durable de webhooks.
        Task.FromResult(_localBroker && !_subscribedOnce ? HealthCheckResult.Unhealthy()
            : !_connected || receiver.HasFailures ? HealthCheckResult.Degraded() : HealthCheckResult.Healthy());

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dispatch disconnected ({FailureType}). Reconnecting.")]
    private static partial void Disconnected(ILogger logger, string failureType);
}

internal static class DispatchReconnect
{
    internal static Task WaitAsync(int seconds, CancellationToken ct) => Task.Delay(TimeSpan.FromSeconds(seconds), ct);
}
