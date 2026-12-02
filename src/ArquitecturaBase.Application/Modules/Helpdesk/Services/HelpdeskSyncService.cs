using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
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
/// llamar a Jira. No abre límites: cada uno es un método de <see cref="IHelpdeskSyncSteps"/>.
/// </summary>
internal sealed partial class HelpdeskSyncService(
    IHelpdeskSyncSteps steps,
    IHelpdeskTicketClient tickets,
    IOptions<HelpdeskOptions> options,
    ILogger<HelpdeskSyncService> logger) : IHelpdeskSyncService
{
    public async Task<Result> RefreshAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsEnabled) return Result.Success();

        return await OperationLog.RunAsync(logger, "RefreshHelpdesk", async () =>
        {
            var reserved = await steps.ReserveAsync(cancellationToken);
            if (reserved.IsFailure) return Result.Failure(reserved.Error);
            if (reserved.Value is not { } query) return Result.Success();

            var fetched = await FetchAsync(query.Minutes, cancellationToken);
            if (fetched is null)
            {
                var failed = await steps.FailAsync(query, cancellationToken);
                return failed.IsFailure ? failed : Result.Failure(HelpdeskSyncErrors.JiraUnavailable);
            }

            return await steps.SaveAsync(query, fetched, cancellationToken);
        });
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

            fetched.Add(new HelpdeskSyncedTicketResponse(change.Key, change.Status, comments.Comments));
        }

        return fetched;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not list the changed tickets (window of {Minutes} minutes); nothing stored changed")]
    private static partial void ChangesNotListed(ILogger logger, int? minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jira did not list the comments of ticket {TicketKey}; nothing stored changed")]
    private static partial void CommentsNotListed(ILogger logger, string ticketKey);
}
