using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Infrastructure.Delivery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// Manda el próximo mensaje listo de la cola de acceso de WhatsApp cuando llega su aviso de Wolverine (ADR 0039, MW3), un intento por
/// reserva en lugar del worker que revisaba cada 0,5 s y esperaba 6 s en memoria:
/// <list type="bullet">
/// <item>intenta tomar el turno del destinatario (<see cref="IWhatsAppDispatchCoordinator"/>), compartido con la salida del chat.
/// Si está ocupado, difiere ese envío sin gastar un intento y deja avanzar la cola;</item>
/// <item>si la Api se apaga antes del POST a Meta (esperando la fila o la lease de Redis), devuelve la entrega a pendiente para el próximo
/// arranque y devuelve <c>false</c>; una vez tomada la lease, el POST usa <see cref="IWhatsAppDispatchLease.LostOwnership"/>;</item>
/// <item>una falla transitoria de Meta vuelve a la cola con <c>WhatsApp:RetryDelaySeconds</c> hasta <see cref="MaxAttempts"/> intentos en
/// total, salvo que el próximo intento caiga después de <c>ExpiresAtUtc</c>, en cuyo caso se descarta como vencido;</item>
/// <item>lo rechazado para siempre cierra fallido, y lo incierto (timeout, respuesta cortada, 5xx sin código) queda incierto y nunca se
/// reenvía (ADR 0018).</item>
/// </list>
/// Los logs llevan el número enmascarado, el motivo y el código de Meta: nunca el cuerpo, el código de ingreso, la URL ni el token.
/// </summary>
internal sealed partial class WhatsAppAccessProcessor(
    IDurableDeliverySource<WhatsAppOutboundMessage> source,
    IServiceScopeFactory scopeFactory,
    IOptions<WhatsAppOptions> options,
    IPhoneNumberParser phoneNumberParser,
    WhatsAppHealth health,
    TimeProvider timeProvider,
    IWhatsAppDispatchCoordinator coordinator,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppAccessProcessor> logger)
    : IWhatsAppAccessProcessor
{
    public const int MaxAttempts = 3;

    private static readonly TimeSpan RecordTimeout = TimeSpan.FromSeconds(10);

    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
        if (stopping.IsCancellationRequested)
        {
            return false;
        }

        ClaimedDelivery<WhatsAppOutboundMessage>? claimed;
        try
        {
            claimed = await source.ClaimNextAsync(stopping.Token);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            return false;
        }

        if (claimed is null)
        {
            return !stopping.IsCancellationRequested;
        }

        if (await SendAttemptAsync(claimed, stopping.Token))
        {
            return true;
        }

        // H8: la Api se apagó antes de llamar a Meta: vuelve a pendiente para el próximo arranque y no se toma nada nuevo.
        using var releaseTimeout = new CancellationTokenSource(RecordTimeout);
        await source.ReleaseAsync(claimed.Id, releaseTimeout.Token);
        return false;
    }

    private async Task<bool> SendAttemptAsync(ClaimedDelivery<WhatsAppOutboundMessage> claimed, CancellationToken stoppingToken)
    {
        var message = claimed.Message;
        var messageType = message.GetType().Name;
        var recipient = phoneNumberParser.Mask(message.To);
        var attempt = claimed.SendFailures + 1;

        if (message.ExpiresAtUtc is { } expiresAtUtc && timeProvider.GetUtcNow().UtcDateTime >= expiresAtUtc)
        {
            LogExpiredWaitingForTurn(logger, messageType, recipient);
            WhatsAppMetrics.RecordAccess("expired");
            await SettleUnsentAsync(claimed.Id, message, messageType, recipient);
            return true;
        }

        IWhatsAppDispatchLease? lease;
        try
        {
            stoppingToken.ThrowIfCancellationRequested();
            lease = await coordinator.TryAcquireAsync(message.To, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            LogGivenBack(logger, messageType, recipient);
            return false;
        }
        catch (Exception exception)
        {
            LogTurnUnavailable(logger, messageType, recipient, exception.GetType().Name);
            WhatsAppMetrics.RecordAccess("turnUnavailable");
            var turnWait = TimeSpan.FromSeconds(options.Value.RetryDelaySeconds);
            await DeferTurnAsync(claimed, messageType, recipient, turnWait);
            return true;
        }

        if (lease is null)
        {
            await DeferTurnAsync(claimed, messageType, recipient, WhatsAppDispatchPacing.RecipientWait);
            return true;
        }

        WhatsAppSendResult result;
        try
        {
            // H8: con el turno tomado, la llamada termina con su plazo o la lease perdida, sin que la corte el apagado.
            await using var scope = scopeFactory.CreateAsyncScope();
            var client = scope.ServiceProvider.GetRequiredService<IWhatsAppCloudClient>();
            lease.MarkProviderInvoked();
            result = await client.SendAsync(message, lease.LostOwnership);
        }
        catch (OperationCanceledException)
        {
            result = WhatsAppSendResult.Uncertain();
        }
        catch (Exception exception)
        {
            LogUnexpectedFailure(logger, messageType, recipient, exception);
            await ReleaseTurnAsync(lease, messageType, recipient);
            await SettleUnsentAsync(claimed.Id, message, messageType, recipient);
            return true;
        }

        await ReleaseTurnAsync(lease, messageType, recipient);

        if (result.IsSent)
        {
            health.ReportSent();
            LogSent(logger, messageType, recipient);
            WhatsAppMetrics.RecordAccess("sent");
            using var sentSettle = new CancellationTokenSource(RecordTimeout);
            await RecordSentAsync(message, result.WaMessageId!, messageType, recipient, sentSettle.Token);
            await source.CompleteAsync(claimed.Id, sentSettle.Token);
            return true;
        }

        if (result.OutcomeUncertain)
        {
            // H7 y ADR 0018: Meta pudo haberlo recibido: nunca se reintenta ni se informa como no enviado.
            LogUncertain(logger, messageType, recipient);
            WhatsAppMetrics.RecordAccess("uncertain");
            using var uncertainSettle = new CancellationTokenSource(RecordTimeout);
            await RecordUncertainAsync(message, messageType, recipient, uncertainSettle.Token);
            await source.CompleteAsync(claimed.Id, uncertainSettle.Token);
            return true;
        }

        var failure = result.Failure!.Value;

        if (failure.IsTokenProblem())
        {
            health.ReportTokenProblem(failure);
            if (failure == WhatsAppSendFailure.InvalidToken)
            {
                LogInvalidToken(logger, messageType, recipient, result.MetaErrorCode);
            }
            else
            {
                LogMissingPermission(logger, messageType, recipient, result.MetaErrorCode);
            }

            WhatsAppMetrics.RecordAccess("failed");
            await SettleUnsentAsync(claimed.Id, message, messageType, recipient);
            return true;
        }

        if (!failure.IsRetryable())
        {
            LogNotSent(logger, messageType, recipient, failure, result.MetaErrorCode);
            WhatsAppMetrics.RecordAccess("failed");
            await SettleUnsentAsync(claimed.Id, message, messageType, recipient);
            return true;
        }

        if (attempt >= MaxAttempts)
        {
            LogDropped(logger, messageType, recipient, MaxAttempts, failure, result.MetaErrorCode);
            WhatsAppMetrics.RecordAccess("failed");
            await SettleUnsentAsync(claimed.Id, message, messageType, recipient);
            return true;
        }

        var delay = TimeSpan.FromSeconds(options.Value.RetryDelaySeconds);
        using var retrySettle = new CancellationTokenSource(RecordTimeout);
        switch (await source.RetryAfterAsync(claimed.Id, delay, retrySettle.Token))
        {
            case DeliveryRetry.Waits:
                LogRetry(logger, messageType, recipient, failure, result.MetaErrorCode, attempt, MaxAttempts, delay.TotalSeconds);
                WhatsAppMetrics.RecordAccess("retry");
                return true;

            case DeliveryRetry.Expired:
                LogExpiredBeforeRetry(logger, messageType, recipient, failure, result.MetaErrorCode);
                WhatsAppMetrics.RecordAccess("expired");
                await RecordUnsentAsync(message, messageType, recipient, retrySettle.Token);
                return true;

            default:
                LogNotReturned(logger, messageType, recipient, failure, result.MetaErrorCode);
                return true;
        }
    }

    private async Task DeferTurnAsync(ClaimedDelivery<WhatsAppOutboundMessage> claimed, string messageType, string recipient, TimeSpan delay)
    {
        using var timeout = new CancellationTokenSource(RecordTimeout);
        if (await source.DeferAsync(claimed.Id, delay, timeout.Token) == DeliveryRetry.Expired)
        {
            LogExpiredWaitingForTurn(logger, messageType, recipient);
            WhatsAppMetrics.RecordAccess("expired");
            await RecordUnsentAsync(claimed.Message, messageType, recipient, timeout.Token);
        }
    }

    private async Task SettleUnsentAsync(Guid deliveryId, WhatsAppOutboundMessage message, string messageType, string recipient)
    {
        using var bounded = new CancellationTokenSource(RecordTimeout);
        await RecordUnsentAsync(message, messageType, recipient, bounded.Token);
        await source.CompleteAsync(deliveryId, bounded.Token);
    }

    private async Task RecordSentAsync(
        WhatsAppOutboundMessage message,
        string waMessageId,
        string messageType,
        string recipient,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppDeliveryService>()
                .RecordSentAsync(message, waMessageId, cancellationToken);
        }
        catch (Exception exception)
        {
            LogNotRecorded(logger, messageType, recipient, exception);
        }
    }

    private async Task RecordUncertainAsync(
        WhatsAppOutboundMessage message,
        string messageType,
        string recipient,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppDeliveryService>()
                .RecordUncertainAsync(message, cancellationToken);
        }
        catch (Exception exception)
        {
            LogUncertainNotRecorded(logger, messageType, recipient, exception);
        }
    }

    private async Task RecordUnsentAsync(
        WhatsAppOutboundMessage message,
        string messageType,
        string recipient,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IWhatsAppDeliveryService>()
                .RecordUnsentAsync(message, cancellationToken);
        }
        catch (Exception exception)
        {
            LogUnsentNotRecorded(logger, messageType, recipient, exception);
        }
    }

    private async Task ReleaseTurnAsync(IWhatsAppDispatchLease lease, string messageType, string recipient)
    {
        try
        {
            await lease.DisposeAsync();
        }
        catch (Exception exception)
        {
            LogTurnNotReleased(logger, messageType, recipient, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The {MessageType} to {Recipient} was given back to the queue: the host stopped before it was sent")]
    private static partial void LogGivenBack(ILogger logger, string messageType, string recipient);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The turn to write to {Recipient} for the {MessageType} could not be taken ({ExceptionType}); it waits and tries again")]
    private static partial void LogTurnUnavailable(ILogger logger, string messageType, string recipient, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {MessageType} to {Recipient} expired while it waited for its turn: it is not sent")]
    private static partial void LogExpiredWaitingForTurn(ILogger logger, string messageType, string recipient);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {MessageType} to {Recipient} failed with {Failure} (Meta code {MetaErrorCode}) and expired before another attempt: it was dropped")]
    private static partial void LogExpiredBeforeRetry(
        ILogger logger,
        string messageType,
        string recipient,
        WhatsAppSendFailure failure,
        int? metaErrorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending the {MessageType} to {Recipient} failed with {Failure} (Meta code {MetaErrorCode}) and it could not go back to the queue: it stays claimed and is not sent again")]
    private static partial void LogNotReturned(
        ILogger logger,
        string messageType,
        string recipient,
        WhatsAppSendFailure failure,
        int? metaErrorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The turn to write to {Recipient} for the {MessageType} could not be released; it expires on its own")]
    private static partial void LogTurnNotReleased(ILogger logger, string messageType, string recipient, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {MessageType} to {Recipient} may have reached Meta: it is not sent again")]
    private static partial void LogUncertain(ILogger logger, string messageType, string recipient);

    [LoggerMessage(Level = LogLevel.Information, Message = "The {MessageType} to {Recipient} was sent")]
    private static partial void LogSent(ILogger logger, string messageType, string recipient);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The {MessageType} to {Recipient} was sent but could not be saved in the history; it is not sent again")]
    private static partial void LogNotRecorded(ILogger logger, string messageType, string recipient, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The {MessageType} to {Recipient} may have reached Meta and that could not be saved")]
    private static partial void LogUncertainNotRecorded(ILogger logger, string messageType, string recipient, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The {MessageType} to {Recipient} was not sent and that could not be saved")]
    private static partial void LogUnsentNotRecorded(ILogger logger, string messageType, string recipient, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Sending the {MessageType} to {Recipient} failed with {Failure} (Meta code {MetaErrorCode}, attempt {Attempt} of {MaxAttempts}); retrying in {DelaySeconds} s")]
    private static partial void LogRetry(
        ILogger logger,
        string messageType,
        string recipient,
        WhatsAppSendFailure failure,
        int? metaErrorCode,
        int attempt,
        int maxAttempts,
        double delaySeconds);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The {MessageType} to {Recipient} was not sent: {Failure} (Meta code {MetaErrorCode})")]
    private static partial void LogNotSent(
        ILogger logger,
        string messageType,
        string recipient,
        WhatsAppSendFailure failure,
        int? metaErrorCode);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The {MessageType} to {Recipient} was dropped after {MaxAttempts} attempts: {Failure} (Meta code {MetaErrorCode})")]
    private static partial void LogDropped(
        ILogger logger,
        string messageType,
        string recipient,
        int maxAttempts,
        WhatsAppSendFailure failure,
        int? metaErrorCode);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "WhatsApp rejected the access token (Meta code {MetaErrorCode}); the {MessageType} to {Recipient} was not sent. Load a new token in WhatsApp:AccessToken and restart the Api, which reads it at startup")]
    private static partial void LogInvalidToken(ILogger logger, string messageType, string recipient, int? metaErrorCode);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The WhatsApp access token lacks a permission (Meta code {MetaErrorCode}); the {MessageType} to {Recipient} was not sent. Give the system user the WhatsApp account and a token with whatsapp_business_messaging in WhatsApp:AccessToken, then restart the Api, which reads it at startup")]
    private static partial void LogMissingPermission(ILogger logger, string messageType, string recipient, int? metaErrorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending the {MessageType} to {Recipient} failed unexpectedly; the message was dropped")]
    private static partial void LogUnexpectedFailure(ILogger logger, string messageType, string recipient, Exception exception);
}
