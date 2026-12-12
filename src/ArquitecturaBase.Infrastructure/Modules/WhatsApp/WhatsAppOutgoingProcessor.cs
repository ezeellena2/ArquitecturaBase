using System.Diagnostics;
using System.Security.Cryptography;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>
/// Manda el próximo envío de un contacto cuando llega su aviso (ADR 0039, MW2d), en lugar del worker que buscaba el envío más viejo
/// de todos cada 2 s: recupera el que quedó a medias, reserva la cabeza del chat, toma el turno de escribirle a esa persona en Redis
/// y llama a Meta, cada paso en su scope. Cuándo vuelve el contacto lo decide la vuelta de Application. Después de cada vuelta, lo que
/// espera en la salida alimenta los medidores (H9, H12) como máximo cada 30 s, sin un reloj en reposo.
/// </summary>
internal sealed partial class WhatsAppOutgoingProcessor(
    IServiceScopeFactory scopes, IWhatsAppDispatchCoordinator coordinator, TimeProvider timeProvider, WhatsAppHealth health,
    ILogger<WhatsAppOutgoingProcessor> logger) : IWhatsAppOutgoingProcessor
{
    private static readonly TimeSpan WorkloadInterval = TimeSpan.FromSeconds(30);
    private long lastWorkloadTimestamp = long.MinValue;

    public async Task<bool> RunContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        var progressed = await SendNextAsync(contactId, cancellationToken);
        if (!cancellationToken.IsCancellationRequested)
        {
            await ObserveWorkloadAsync(cancellationToken);
        }

        return progressed;
    }

    private async Task<bool> SendNextAsync(Guid contactId, CancellationToken cancellationToken)
    {
        WhatsAppDispatchReservationResponse reservation;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>();
            await service.RecoverExpiredAsync(contactId, cancellationToken);
            reservation = (await service.ReserveAsync(contactId, cancellationToken)).Value;
        }

        var operation = reservation.Operation;
        if (operation is null) { return reservation.Progressed; }
        // H19: the send continues the trace where it was written; the call to Meta goes as its child.
        using var activity = WhatsAppTelemetry.StartOutgoing(operation.TraceParent, operation.Origin, operation.Kind);
        string? providerId = null;
        var uncertain = false;
        var retry = false;
        var providerInvoked = false;
        var waitingForTurn = false;
        var notPrepared = false;
        string? failureCode = null;
        var flowSend = operation.Kind is WhatsAppOutgoingMessageKind.Flow or WhatsAppOutgoingMessageKind.FlowTemplate;
        var resumeSend = operation.Kind == WhatsAppOutgoingMessageKind.ResumeTemplate;
        try
        {
            WhatsAppOutboundMessage? message = operation.Kind switch
            {
                WhatsAppOutgoingMessageKind.Flow or WhatsAppOutgoingMessageKind.FlowTemplate or WhatsAppOutgoingMessageKind.ResumeTemplate => null,
                WhatsAppOutgoingMessageKind.QuickReplies => new WhatsAppReplyButtonsMessage(operation.To, operation.Body,
                    (operation.QuickReplies ?? []).Select(reply => new WhatsAppReplyButton(reply.Id, reply.Title)).ToArray()),
                WhatsAppOutgoingMessageKind.LocationRequest => new WhatsAppLocationRequestMessage(operation.To, operation.Body),
                WhatsAppOutgoingMessageKind.List => new WhatsAppListMessage(operation.To, operation.Body,
                    operation.ListButton ?? throw new InvalidOperationException("A list send has no button."),
                    (operation.QuickReplies ?? []).Select(row => new WhatsAppListRow(row.Id, row.Title, row.Description)).ToArray()),
                _ => new WhatsAppTextMessage(operation.To, operation.Body),
            };
            if (operation.Origin == WhatsAppMessageOrigin.FormAction && operation.Kind == WhatsAppOutgoingMessageKind.Document)
            {
                message = null;
                var document = operation.Document ?? throw new InvalidOperationException("A document send has no private metadata.");
                var mediaId = operation.DocumentMediaId;
                if (mediaId is null)
                {
                    using var preparationTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(90), timeProvider);
                    using var preparationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, preparationTimeout.Token);
                    var preparationToken = preparationCancellation.Token;
                    await using var preparation = scopes.CreateAsyncScope();
                    var store = preparation.ServiceProvider.GetRequiredService<IPrivateFileStore>();
                    await using var content = await store.OpenReadAsync(document.StorageKey, preparationToken);
                    await using var verified = content is null ? null : await ReadDocumentAsync(content, document, preparationToken);
                    mediaId = verified is null ? null : await preparation.ServiceProvider.GetRequiredService<IWhatsAppMediaUploadClient>()
                        .UploadAsync(document, verified, preparationToken);
                    failureCode = verified is null ? WhatsAppFormActionErrors.DocumentUnavailable.Code : WhatsAppFormActionErrors.UploadFailed.Code;
                    if (mediaId is null) LogDocumentNotUploaded(logger, operation.Id, failureCode);
                    else
                    {
                        failureCode = null;
                        // H8: the uploaded document's id is kept with a bounded token, also while the host stops.
                        using var recordTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), timeProvider);
                        await using var recording = scopes.CreateAsyncScope();
                        var recorded = await recording.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>()
                            .RecordFormActionMediaAsync(operation.Id, operation.DispatchReservationId!.Value, mediaId, recordTimeout.Token);
                        if (recorded.IsFailure || !recorded.Value) return true;
                    }
                }
                if (mediaId is not null) message = new WhatsAppDocumentMessage(operation.To, mediaId, document.Name, operation.Body);
            }
            if (message is not null || flowSend || resumeSend)
            {
                // H8: waiting for the turn to write to this person stops with the host; once it is taken, the send ends within its
                // own deadline (the client's timeouts or a lost lease) instead of being cut by the shutdown.
                waitingForTurn = true;
                await using var lease = new TurnRelease(await coordinator.AcquireAsync(operation.To, cancellationToken), logger, operation.Id);
                waitingForTurn = false;
                using var sending = CancellationTokenSource.CreateLinkedTokenSource(lease.LostOwnership);
                await using var scope = scopes.CreateAsyncScope();
                if (flowSend)
                {
                    if (operation.FlowSessionId is null) throw new InvalidOperationException("A Flow send has no session.");
                    var prepared = await scope.ServiceProvider.GetRequiredService<IWhatsAppFormMessageDispatchService>()
                        .PrepareAsync(operation.Id, sending.Token);
                    if (prepared.IsSuccess) message = prepared.Value;
                    else { failureCode = prepared.Error.Code; notPrepared = true; }
                }
                else if (resumeSend)
                {
                    var approved = await scope.ServiceProvider.GetRequiredService<IWhatsAppChatTemplates>().FindResumeAsync(sending.Token);
                    if (approved.IsFailure) failureCode = approved.Error.Code;
                    else if (operation.QuickReplies is [var reply] && reply.Id == WhatsAppResumeTemplateReply.Id(approved.Value.Revision)
                        && reply.Title == approved.Value.ButtonText && operation.Body == approved.Value.Body)
                        message = new WhatsAppResumeTemplateMessage(operation.To, approved.Value, reply.Id);
                    else failureCode = WhatsAppTemplateErrors.Changed.Code;
                    notPrepared = message is null;
                }
                if (message is null) throw new InvalidOperationException("The outgoing message could not be prepared.");
                var dispatch = scope.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>();
                if (resumeSend || operation.Kind == WhatsAppOutgoingMessageKind.FlowTemplate)
                {
                    var valid = await dispatch.RevalidateTemplateAsync(operation.ContactId, operation.Id, message.To, sending.Token);
                    if (valid.IsFailure)
                    {
                        notPrepared = true;
                        failureCode = valid.Error.Code;
                        throw new InvalidOperationException("The reserved template can no longer be sent.");
                    }
                }
                if (operation.Origin is WhatsAppMessageOrigin.FormAction or WhatsAppMessageOrigin.Assistant)
                {
                    var started = operation.Origin == WhatsAppMessageOrigin.Assistant
                        ? await dispatch.MarkAssistantMessageEffectAsync(operation.ContactId, operation.Id, operation.DispatchReservationId!.Value, sending.Token)
                        : await dispatch.MarkFormActionMessageEffectAsync(operation.ContactId, operation.Id, operation.DispatchReservationId!.Value, sending.Token);
                    if (started.IsFailure || !started.Value) return true;
                }
                var client = scope.ServiceProvider.GetRequiredService<IWhatsAppCloudClient>();
                providerInvoked = true;
                lease.MarkProviderInvoked();
                var result = await client.SendAsync(message, sending.Token);
                providerId = result.WaMessageId;
                if (!result.IsSent && operation.Origin == WhatsAppMessageOrigin.FormAction)
                    failureCode = result.Failure == WhatsAppSendFailure.OutsideCustomerServiceWindow
                        ? WhatsAppFormActionErrors.WindowClosed.Code : WhatsAppFormActionErrors.SendRejected.Code;
                // H9: a send of the chat or of the assistant keeps why it did not go out, one stable code per kind of refusal.
                else if (!result.IsSent && !result.OutcomeUncertain && result.Failure is { } refusal) failureCode = refusal.ToSendError().Code;
                // H7: what may have reached Meta stays uncertain; what did not go out, and is worth retrying, waits for its next
                // attempt in its place, twice at most: the third refusal fails as any other.
                uncertain = result.OutcomeUncertain;
                if (!result.OutcomeUncertain && result.Failure is { } refused && refused.IsRetryable())
                {
                    retry = operation.DispatchRetries < WhatsAppDispatchPacing.MaxRetries;
                    if (retry) LogRetryLater(logger, operation.Id, refused, result.MetaErrorCode, operation.DispatchRetries + 1, WhatsAppDispatchPacing.MaxRetries);
                    else LogRetriesExhausted(logger, operation.Id, refused, result.MetaErrorCode, WhatsAppDispatchPacing.MaxRetries);
                }
                // H9: what did not go out says so in the log, with the id of the send and the code of Meta.
                else if (result.OutcomeUncertain) LogUncertainSend(logger, operation.Id);
                else if (!result.IsSent && result.Failure is { } notSent)
                {
                    if (notSent.IsTokenProblem()) LogTokenRefused(logger, operation.Id, notSent, result.MetaErrorCode);
                    else LogNotSent(logger, operation.Id, notSent, result.MetaErrorCode);
                }
                if (result.IsSent) { health.ReportSent(); }
                else if (result.Failure is { } failure && failure.IsTokenProblem()) { health.ReportTokenProblem(failure); }
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested && !providerInvoked)
        {
            // H8: the host stopped before Meta was called (waiting for its turn or preparing): back to the queue, nothing sent. Any
            // failure on the way counts, since the host may be taking services down; a real fault fails on the next copy.
            LogReturnedUnsent(logger);
            WhatsAppMetrics.RecordOutgoing("returned", operation.Origin);
            using var returnTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), timeProvider);
            await using var giving = scopes.CreateAsyncScope();
            await giving.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>()
                .ReturnUnsentAsync(operation.ContactId, operation.Id, operation.DispatchReservationId, null, returnTimeout.Token);
            return true;
        }
        catch (Exception exception) when (waitingForTurn)
        {
            // H3: the turn to write to this person could not be taken (Redis down, or a copy that died holding it). Meta was not
            // called, so it goes back to the queue in its place and waits, without spending one of its retries; meanwhile the
            // other chats go on.
            LogTurnUnavailable(logger, operation.Id, exception.GetType().Name);
            WhatsAppMetrics.RecordOutgoing("returned", operation.Origin);
            using var returnTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), timeProvider);
            await using var giving = scopes.CreateAsyncScope();
            await giving.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>()
                .ReturnUnsentAsync(operation.ContactId, operation.Id, operation.DispatchReservationId, WhatsAppDispatchPacing.RetryWait, returnTimeout.Token);
            return true;
        }
        catch (Exception exception)
        {
            uncertain = providerInvoked;
            // H9: the log says which send and why: a Flow that did not prepare says its code; anything else, its exception.
            if (providerInvoked) LogDispatchUnknown(logger, operation.Id, exception);
            else if (notPrepared)
            {
                LogDispatchNotPrepared(logger, operation.Id, failureCode!);
                retry = failureCode == WhatsAppTemplateErrors.LookupUnavailable.Code
                    && operation.DispatchRetries < WhatsAppDispatchPacing.MaxRetries;
            }
            else LogDispatchFailedBeforeProvider(logger, operation.Id, exception);
            if (operation.Origin == WhatsAppMessageOrigin.FormAction)
                failureCode ??= operation.Kind == WhatsAppOutgoingMessageKind.Document ? WhatsAppFormActionErrors.DocumentUnavailable.Code : WhatsAppFormActionErrors.SendRejected.Code;
        }

        // H8: every outcome, of every origin, is confirmed with a bounded token independent of shutdown. Interrupted effects
        // without an id are recovered as Uncertain.
        using var completionTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), timeProvider);
        await using var completion = scopes.CreateAsyncScope();
        var completing = completion.ServiceProvider.GetRequiredService<IWhatsAppChatDispatchService>();
        WhatsAppMetrics.RecordOutgoing(retry ? "retry" : providerId is not null ? "sent" : uncertain ? "uncertain" : "failed", operation.Origin);
        if (!retry && providerId is null) activity?.SetStatus(ActivityStatusCode.Error);
        if (retry) await completing.RetryLaterAsync(operation.ContactId, operation.Id, operation.DispatchReservationId, completionTimeout.Token);
        else await completing.CompleteAsync(operation.ContactId, operation.Id, providerId, uncertain, completionTimeout.Token, operation.DispatchReservationId, failureCode);
        return true;
    }

    private async Task ObserveWorkloadAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetTimestamp();
        var previous = Volatile.Read(ref lastWorkloadTimestamp);
        if ((previous != long.MinValue && timeProvider.GetElapsedTime(previous, now) < WorkloadInterval)
            || Interlocked.CompareExchange(ref lastWorkloadTimestamp, now, previous) != previous)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var snapshot = await scope.ServiceProvider.GetRequiredService<IWhatsAppOutgoingWorkloadReader>().FindAsync(cancellationToken);
            WhatsAppMetrics.ObserveWorkload(snapshot, timeProvider.GetUtcNow().UtcDateTime);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The host stopped while reading them: the send already ended.
        }
        catch (Exception exception) { LogWorkloadFailed(logger, exception); }
    }

    private static async Task<MemoryStream?> ReadDocumentAsync(Stream content, WhatsAppOutgoingDocument document, CancellationToken cancellationToken)
    {
        var result = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await content.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            if (result.Length + read > document.Size) { await result.DisposeAsync(); return null; }
            await result.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        if (result.Length != document.Size || !Convert.ToHexString(SHA256.HashData(result.GetBuffer().AsSpan(0, (int)result.Length)))
            .Equals(document.Sha256, StringComparison.OrdinalIgnoreCase))
        { await result.DisposeAsync(); return null; }
        result.Position = 0;
        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} did not go out ({Failure}, Meta code {MetaErrorCode}); retry {Retry} of {MaxRetries} after its wait.")]
    private static partial void LogRetryLater(ILogger logger, Guid outgoingId, WhatsAppSendFailure failure, int? metaErrorCode, int retry, int maxRetries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} did not go out ({Failure}, Meta code {MetaErrorCode}) after its {MaxRetries} retries; it fails.")]
    private static partial void LogRetriesExhausted(ILogger logger, Guid outgoingId, WhatsAppSendFailure failure, int? metaErrorCode, int maxRetries);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} went back to the queue: the turn to write to its recipient could not be taken ({ExceptionType}).")]
    private static partial void LogTurnUnavailable(ILogger logger, Guid outgoingId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The turn to write to the recipient of the WhatsApp outgoing {OutgoingId} could not be released ({ExceptionType}); it expires on its own.")]
    private static partial void LogTurnNotReleased(ILogger logger, Guid outgoingId, string exceptionType);

    /// <summary>
    /// H3: releasing the turn never overrides what happened to the send: if Redis fails, the lease expires on its own and the
    /// outcome stays as it was.
    /// </summary>
    private sealed class TurnRelease(IWhatsAppDispatchLease lease, ILogger logger, Guid outgoingId) : IAsyncDisposable
    {
        public CancellationToken LostOwnership => lease.LostOwnership;

        public void MarkProviderInvoked() => lease.MarkProviderInvoked();

        public async ValueTask DisposeAsync()
        {
            try { await lease.DisposeAsync(); }
            catch (Exception exception) { LogTurnNotReleased(logger, outgoingId, exception.GetType().Name); }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The WhatsApp outgoing went back to the queue: the host stopped before it was sent.")]
    private static partial void LogReturnedUnsent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} failed before invoking the provider.")]
    private static partial void LogDispatchFailedBeforeProvider(ILogger logger, Guid outgoingId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} could not be prepared ({FailureCode}); the provider was not invoked.")]
    private static partial void LogDispatchNotPrepared(ILogger logger, Guid outgoingId, string failureCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} could not confirm its outcome; it is not repeated automatically.")]
    private static partial void LogDispatchUnknown(ILogger logger, Guid outgoingId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} may have reached Meta: it stays uncertain.")]
    private static partial void LogUncertainSend(ILogger logger, Guid outgoingId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The WhatsApp outgoing {OutgoingId} was not sent: {Failure} (Meta code {MetaErrorCode}).")]
    private static partial void LogNotSent(ILogger logger, Guid outgoingId, WhatsAppSendFailure failure, int? metaErrorCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "The WhatsApp outgoing {OutgoingId} was refused for the access token: {Failure} (Meta code {MetaErrorCode}).")]
    private static partial void LogTokenRefused(ILogger logger, Guid outgoingId, WhatsAppSendFailure failure, int? metaErrorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The document of the WhatsApp outgoing {OutgoingId} was not uploaded ({FailureCode}).")]
    private static partial void LogDocumentNotUploaded(ILogger logger, Guid outgoingId, string failureCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The workload of the WhatsApp outgoing could not be read for its gauges.")]
    private static partial void LogWorkloadFailed(ILogger logger, Exception exception);
}
