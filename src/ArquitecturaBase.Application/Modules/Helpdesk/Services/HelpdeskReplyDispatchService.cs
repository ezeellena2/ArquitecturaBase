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
/// la reserva propia. Una respuesta que reabre el ticket («Sigue pasando» o «Volvió a pasar», fase 6) lo vuelve a «Por hacer»
/// antes de comentar: el cliente mira el estado antes de moverlo, así un reintento no lo reabre dos veces, y si lo movió o lo encontró
/// ya abierto (también después de un movimiento incierto) la confirmación lo anota en el pedido (<c>MarkReopened</c>) aunque el
/// comentario no haya llegado. Sin una transición a «Por hacer» (la cuenta sin «Transicionar incidencias» recibe la lista vacía, no un
/// 403) lo dice su log. Los logs llevan el id de la respuesta, el ticket y los códigos, nunca el texto ni el nombre.
/// </summary>
internal sealed partial class HelpdeskReplyDispatchService(
    IHelpdeskReplyRepository replies,
    IHelpdeskRequestRepository requests,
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

            // The ticket is not done any more whoever holds the reservation now, even if the comment did not arrive: a fact too.
            if (sent.Reopened && await requests.GetAsync(reply.RequestId, ct) is { } request) request.MarkReopened();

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
        if (await replies.GetForDispatchAsync(replyId, ct) is not { } reply
            || reply.State == HelpdeskReplyState.Sent
            || await requests.GetAsync(reply.RequestId, ct) is { TicketStatus: HelpdeskTicketStatus.Deleted })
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
                reply.LastTraceId),
            reply.ReopensTicket);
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

        // The comment goes after the move: if it is already there, the move was done before and nothing is moved again.
        var reopened = false;
        if (work.ReopensTicket)
        {
            switch (await tickets.ReopenAsync(work.TicketKey, cancellationToken))
            {
                case HelpdeskTicketReopenResult.Reopened:
                    TicketReopened(logger, work.ReplyId, work.TicketKey);
                    reopened = true;
                    break;
                case HelpdeskTicketReopenResult.AlreadyOpen:
                    // The client has just read that it is not done: moved by an uncertain attempt, or by support.
                    reopened = true;
                    break;
                case HelpdeskTicketReopenResult.Rejected { StatusCode: null }:
                    NoTransitionToToDo(logger, work.ReplyId, work.TicketKey);
                    return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null);
                case HelpdeskTicketReopenResult.Rejected rejected:
                    ReopenRejected(logger, work.ReplyId, work.TicketKey, rejected.StatusCode);
                    return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null);
                case HelpdeskTicketReopenResult.Uncertain:
                    ReopenUncertain(logger, work.ReplyId, work.TicketKey);
                    return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Uncertain, null);
            }
        }

        switch (await tickets.CommentAsync(work.TicketKey, work.Draft, cancellationToken))
        {
            case HelpdeskCommentCreateResult.Created created:
                CommentCreated(logger, work.ReplyId, work.TicketKey);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Delivered, created.Id, reopened);
            case HelpdeskCommentCreateResult.Rejected rejected:
                CommentRejected(logger, work.ReplyId, work.TicketKey, rejected.StatusCode);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Failed, null, reopened);
            default:
                CommentUncertain(logger, work.ReplyId, work.TicketKey);
                return new HelpdeskReplySendResponse(HelpdeskDispatchOutcome.Uncertain, null, reopened);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk reply {ReplyId} moved ticket {TicketKey} back to to do")]
    private static partial void TicketReopened(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Helpdesk reply {ReplyId} got no certain answer moving ticket {TicketKey} back to to do; nothing was commented")]
    private static partial void ReopenUncertain(ILogger logger, Guid replyId, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not move ticket {TicketKey} of helpdesk reply {ReplyId} back to to do, with status {StatusCode}")]
    private static partial void ReopenRejected(ILogger logger, Guid replyId, string ticketKey, int? statusCode);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Jira offered no transition back to to do for ticket {TicketKey} of helpdesk reply {ReplyId}: check the permission to transition issues of the support account or the workflow")]
    private static partial void NoTransitionToToDo(ILogger logger, Guid replyId, string ticketKey);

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
