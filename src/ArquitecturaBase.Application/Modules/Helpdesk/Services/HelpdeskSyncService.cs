using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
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
/// La consulta a pedido a Jira (ADR 0018): reserva con <see cref="IHelpdeskSyncSteps"/>, llama a Jira sin transacción (los
/// tickets que cambiaron y los comentarios <c>#cliente</c> de cada uno) y guarda en otro límite; si Jira no contesta para
/// alguno, anota el fallo y no se toca ningún pedido. Dentro del minuto la reserva repite el resultado de la anterior sin
/// llamar a la búsqueda global. Cuando llega <c>requestId</c> (al abrir un pedido) y quien consulta puede abrirlo
/// (<see cref="HelpdeskAccessPolicy"/>: quien pidió, quien sigue, <c>helpdesk.readall</c> o, abierto, <c>helpdesk.request</c>),
/// comprueba también si su ticket sigue en Jira (<c>GET /rest/api/3/issue/{key}?fields=status,statuscategorychangedate</c>) y, si
/// Jira responde 404, lo marca como eliminado en Jira. La misma consulta puntual corre cuando vuelve la falla de un pedido «Sistema»
/// (fase 6), sin persona: si su ticket ya está «Listo» en Jira, guarda su estado y sus comentarios antes de contarla.
/// </summary>
internal sealed partial class HelpdeskSyncService(
    IHelpdeskSyncSteps steps,
    IHelpdeskRequestReader reader,
    ICurrentUser currentUser,
    HelpdeskAccessPolicy access,
    IHelpdeskTicketClient tickets,
    IOptions<HelpdeskOptions> options,
    ILogger<HelpdeskSyncService> logger) : IHelpdeskSyncService
{
    public async Task<Result> RefreshAsync(CancellationToken cancellationToken, Guid? requestId = null, Guid? actorUserId = null)
    {
        if (!options.Value.IsEnabled) return Result.Success();

        return await OperationLog.RunRoundAsync(logger, "RefreshHelpdesk", async () =>
        {
            var reserved = await steps.ReserveAsync(cancellationToken);
            if (reserved.IsFailure) return Result.Failure(reserved.Error);

            IReadOnlyList<HelpdeskSyncedTicketResponse>? fetched = null;
            if (reserved.Value is { } query)
            {
                fetched = await FetchAsync(query.Minutes, cancellationToken);
                if (fetched is null)
                {
                    var failed = await steps.FailAsync(query, cancellationToken);
                    return failed.IsFailure ? failed : Result.Failure(HelpdeskSyncErrors.JiraUnavailable);
                }

                var saved = await steps.SaveAsync(query, fetched, cancellationToken);
                if (saved.IsFailure) return saved;
            }

            if (requestId is not { } id) return Result.Success();
            return await CheckOpenedTicketAsync(id, fetched, actorUserId, cancellationToken);
        });
    }

    public async Task<Result> RefreshSystemTicketAsync(string fingerprint, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        if (!options.Value.IsEnabled) return Result.Success();

        return await OperationLog.RunAsync(logger, "RefreshHelpdeskSystemTicket", async () =>
        {
            // Once a minute per request at most, as when a person opens it: the failure that comes back is what asks.
            var started = await steps.StartSystemTicketCheckAsync(fingerprint, cancellationToken);
            if (started.IsFailure) return Result.Failure(started.Error);
            if (started.Value is not { } check) return Result.Success();

            switch (await tickets.CheckTicketAsync(check.TicketKey, cancellationToken))
            {
                case HelpdeskTicketPresenceResult.Exists { Status: HelpdeskTicketStatus.Done } done:
                    if (await tickets.ListCustomerCommentsAsync(check.TicketKey, cancellationToken) is not HelpdeskCustomerCommentsResult.Listed comments)
                    {
                        CommentsNotListed(logger, check.TicketKey);
                        return Result.Failure(HelpdeskSyncErrors.JiraUnavailable);
                    }

                    return await steps.ApplyTicketAsync(check.RequestId,
                        new HelpdeskSyncedTicketResponse(check.TicketKey, done.Status, comments.Comments, done.StatusCategoryChangedAtUtc),
                        cancellationToken);
                case HelpdeskTicketPresenceResult.Exists:
                    return Result.Success();
                case HelpdeskTicketPresenceResult.NotFound:
                    return await steps.MarkDeletedAsync(check.RequestId, cancellationToken);
                default:
                    return FailCheck(check.TicketKey);
            }
        });
    }

    private async Task<Result> CheckOpenedTicketAsync(Guid requestId, IReadOnlyList<HelpdeskSyncedTicketResponse>? fetched,
        Guid? actorUserId, CancellationToken cancellationToken)
    {
        if ((actorUserId ?? currentUser.UserId) is not { } userId) return Result.Success();

        var target = await reader.FindSyncTargetAsync(requestId, userId, cancellationToken);
        if (target?.TicketKey is not { } ticketKey || target.TicketStatus == HelpdeskTicketStatus.Deleted)
        {
            return Result.Success();
        }

        // The same rule that opens the request: who asked, who follows, helpdesk.readall or, while open, helpdesk.request.
        var isOpen = HelpdeskRequest.IsOpenState(target.State, ticketKey, target.TicketStatus);
        if (!await access.CanSeeAsync(userId, target.RequesterUserId, target.IsFollowing, isOpen, cancellationToken))
        {
            return Result.Success();
        }

        if (fetched?.Any(ticket => string.Equals(ticket.Key, ticketKey, StringComparison.Ordinal)) == true)
        {
            return Result.Success();
        }

        // Once a minute per request at most (AB-257): opening it again inside the minute does not ask Jira.
        var started = await steps.StartTicketCheckAsync(requestId, cancellationToken);
        if (started.IsFailure) return Result.Failure(started.Error);
        if (!started.Value) return Result.Success();

        switch (await tickets.CheckTicketAsync(ticketKey, cancellationToken))
        {
            case HelpdeskTicketPresenceResult.Exists exists
                when (target.TicketStatus ?? HelpdeskTicketStatus.ToDo) != exists.Status
                    || (exists.Status == HelpdeskTicketStatus.Done
                        && exists.StatusCategoryChangedAtUtc is { } changedAtUtc
                        && target.ClosedAtUtc != changedAtUtc):
                if (await tickets.ListCustomerCommentsAsync(ticketKey, cancellationToken) is not HelpdeskCustomerCommentsResult.Listed comments)
                {
                    CommentsNotListed(logger, ticketKey);
                    return Result.Failure(HelpdeskSyncErrors.JiraUnavailable);
                }

                return await steps.ApplyTicketAsync(requestId,
                    new HelpdeskSyncedTicketResponse(ticketKey, exists.Status, comments.Comments, exists.StatusCategoryChangedAtUtc),
                    cancellationToken);
            case HelpdeskTicketPresenceResult.Exists:
                return Result.Success();
            case HelpdeskTicketPresenceResult.NotFound:
                return await steps.MarkDeletedAsync(requestId, cancellationToken);
            default:
                return FailCheck(ticketKey);
        }
    }

    private Result FailCheck(string ticketKey)
    {
        TicketNotChecked(logger, ticketKey);
        return Result.Failure(HelpdeskSyncErrors.JiraUnavailable);
    }

    // The changed tickets with the comments for the person of each one, or null if Jira did not answer for any of them.
    private async Task<IReadOnlyList<HelpdeskSyncedTicketResponse>?> FetchAsync(int? minutes, CancellationToken cancellationToken)
    {
        var changes = await tickets.ListChangedAsync(options.Value.CustomerLabel!, minutes, cancellationToken);
        if (changes is not HelpdeskTicketChangesResult.Listed listed)
        {
            ChangesNotListed(logger, minutes);
            return null;
        }

        var fetched = new List<HelpdeskSyncedTicketResponse>(listed.Tickets.Count);
        foreach (var change in listed.Tickets)
        {
            if (await tickets.ListCustomerCommentsAsync(change.Key, cancellationToken) is not HelpdeskCustomerCommentsResult.Listed comments)
            {
                CommentsNotListed(logger, change.Key);
                return null;
            }

            fetched.Add(new HelpdeskSyncedTicketResponse(change.Key, change.Status, comments.Comments, change.StatusCategoryChangedAtUtc));
        }

        return fetched;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not list the changed tickets (window of {Minutes} minutes); nothing stored changed")]
    private static partial void ChangesNotListed(ILogger logger, int? minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not list the comments of ticket {TicketKey}; nothing stored changed")]
    private static partial void CommentsNotListed(ILogger logger, string ticketKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not answer for ticket {TicketKey}; nothing stored changed")]
    private static partial void TicketNotChecked(ILogger logger, string ticketKey);
}
