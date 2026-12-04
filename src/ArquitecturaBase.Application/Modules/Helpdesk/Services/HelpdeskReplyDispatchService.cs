using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El envío de una respuesta a Jira como comentario, sin duplicar (ADR 0018), con los tres pasos del de los pedidos: la reserva
/// (<c>OnAnyResult</c>, con un dueño nuevo por <see cref="HelpdeskDispatchService.LeaseDuration"/>), el efecto sin transacción
/// (si el intento anterior quedó incierto busca primero el comentario por su marca) y la confirmación. El id de un comentario
/// entregado se guarda aunque la reserva ya no sea propia, porque el comentario existe; un fallo o un incierto sólo cuentan con
/// la reserva propia. Los logs llevan el id de la respuesta, el ticket y los códigos, nunca el texto ni el nombre.
/// </summary>
internal sealed partial class HelpdeskReplyDispatchService(
    IHelpdeskReplyRepository replies,
    IHelpdeskRequestReader reader,
    IHelpdeskTicketClient tickets,
    IOptions<HelpdeskOptions> options,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskReplyDispatchService> logger) : IHelpdeskReplyDispatchService
{
    public async Task<IReadOnlyList<Guid>> ListDueIdsAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled) return [];
        OperationLog.Handling(logger, "ListDueHelpdeskReplies");
        var ids = await reader.ListDueReplyIdsAsync(timeProvider.GetUtcNow().UtcDateTime, HelpdeskDispatchService.DueBatchSize, cancellationToken);
        OperationLog.Handled(logger, "ListDueHelpdeskReplies");
        return ids;
    }

    public async Task<HelpdeskReplyWorkResponse?> ReserveAsync(Guid replyId, CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled) return null;
        OperationLog.Handling(logger, "ReserveHelpdeskReply");
        var reserved = await unitOfWork.ExecuteInTransactionAsync(ct => ReserveCoreAsync(replyId, ct), CommitPolicy.OnAnyResult, cancellationToken);
        OperationLog.Handled(logger, "ReserveHelpdeskReply");
        return reserved.IsSuccess ? reserved.Value : null;
    }

    public async Task<HelpdeskReplySendResponse> SendAsync(HelpdeskReplyWorkResponse work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        OperationLog.Handling(logger, "SendHelpdeskReply");
        var sent = await SendCoreAsync(work, cancellationToken);
        OperationLog.Handled(logger, "SendHelpdeskReply");
        return sent;
    }

    public Task<Result> CompleteAsync(HelpdeskReplyWorkResponse work, HelpdeskReplySendResponse sent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(sent);
        return OperationLog.RunAsync(logger, "CompleteHelpdeskReply", () => unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (await replies.GetAsync(work.ReplyId, ct) is not { } reply) return HelpdeskReplyErrors.Reserved;
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

            // The comment exists in Jira whoever holds the reservation now: its id is a fact.
            if (sent.Outcome == HelpdeskDispatchOutcome.Delivered)
            {
                return reply.MarkSent(sent.CommentId ?? throw new InvalidOperationException("A delivered reply carries its comment id."));
            }

            if (!reply.IsReservedBy(work.Owner, nowUtc)) return HelpdeskReplyErrors.Reserved;
            if (sent.Outcome == HelpdeskDispatchOutcome.Uncertain) reply.RecordUncertain(nowUtc);
            else reply.RecordFailure(nowUtc);
            return Result.Success();
        }, CommitPolicy.OnSuccess, cancellationToken));
    }

    private async Task<Result<HelpdeskReplyWorkResponse?>> ReserveCoreAsync(Guid replyId, CancellationToken ct)
    {
        if (await replies.GetForDispatchAsync(replyId, ct) is not { } reply || reply.State == HelpdeskReplyState.Sent)
        {
            return Result.Success<HelpdeskReplyWorkResponse?>(null);
        }

        // A new owner per reservation: a late result of an earlier reservation, even from this host, is never taken as its own.
        var owner = Guid.CreateVersion7();
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var reserved = reply.Reserve(owner, nowUtc.Add(HelpdeskDispatchService.LeaseDuration), nowUtc);
        if (reserved.IsFailure) return reserved.Error;

        return new HelpdeskReplyWorkResponse(
            reply.Id,
            owner,
            reply.TicketKey,
            reply.LastAttemptUncertain,
            new HelpdeskCommentDraft(
                reply.AuthorName,
                reply.Text,
                reply.CommentMarker,
                reply.Kind,
                reply.AuthorEmail,
                reply.ScreenName,
                reply.ScreenPath,
                reply.AppVersion,
                reply.LastTraceId));
    }

    private async Task<HelpdeskReplySendResponse> SendCoreAsync(HelpdeskReplyWorkResponse work, CancellationToken cancellationToken)
    {
        if (work.SearchFirst)
        {
            switch (await tickets.FindCommentAsync(work.TicketKey, work.Draft.Marker, cancellationToken))
            {
                case HelpdeskCommentFindResult.Found found:
                    CommentFound(logger, work.ReplyId, work.TicketKey);
                    return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Delivered, found.Id);
                case HelpdeskCommentFindResult.Uncertain:
                    SearchUncertain(logger, work.ReplyId, work.TicketKey);
                    return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Uncertain, null);
            }
        }

        switch (await tickets.CommentAsync(work.TicketKey, work.Draft, cancellationToken))
        {
            case HelpdeskCommentCreateResult.Created created:
                CommentCreated(logger, work.ReplyId, work.TicketKey);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Delivered, created.Id);
            case HelpdeskCommentCreateResult.Rejected rejected:
                CommentRejected(logger, work.ReplyId, work.TicketKey, rejected.StatusCode);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null);
            default:
                CommentUncertain(logger, work.ReplyId, work.TicketKey);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Uncertain, null);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk reply {ReplyId} created its comment on ticket {TicketKey}")]
    private static partial void CommentCreated(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk reply {ReplyId} found its comment on ticket {TicketKey} after an uncertain attempt")]
    private static partial void CommentFound(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk reply {ReplyId} got no certain answer commenting on ticket {TicketKey}; the next attempt searches first")]
    private static partial void CommentUncertain(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk reply {ReplyId} got no certain answer searching its comment on ticket {TicketKey}; nothing was created")]
    private static partial void SearchUncertain(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira rejected the comment of helpdesk reply {ReplyId} on ticket {TicketKey} with status {StatusCode}")]
    private static partial void CommentRejected(ILogger logger, Guid replyId, string ticketKey, int statusCode);
}
