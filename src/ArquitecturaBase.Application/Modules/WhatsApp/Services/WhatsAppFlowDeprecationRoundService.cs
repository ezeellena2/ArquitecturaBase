using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Conduce una vuelta de retiro de Flows y calcula la próxima espera sólo entre las versiones que el dueño confirma como no usadas
/// (ADR 0039, MW4). Si queda una sesión abierta sin respuesta, programa el aviso para cuando vence (<c>OpenSessionExpiresAtUtc</c>, H8).
/// </summary>
internal sealed class WhatsAppFlowDeprecationRoundService(
    IWhatsAppFlowDeprecationProcessor processor,
    IWhatsAppFlowReader reader,
    IStructuredFormRetirementSource retirement,
    TimeProvider timeProvider)
    : IWhatsAppFlowDeprecationRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
    {
        DateTime nowUtc;
        WhatsAppFlowDeprecationScheduleRow[] unusedRows;
        Guid[] dueIds;
        Guid? processedBindingId = null;
        WhatsAppFlowDeprecationScheduleRow? refreshedProcessedRow = null;
        try
        {
            nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var rows = await reader.ListDeprecationScheduleAsync(nowUtc, cancellationToken);
            if (rows.Count == 0)
            {
                return null;
            }

            var candidates = rows
                .Select(row => new StructuredFormVersionReference(row.DefinitionId, row.VersionId))
                .Distinct()
                .ToArray();
            var unused = (await retirement.ListUnusedAsync(candidates, cancellationToken)).ToHashSet();
            if (unused.Count == 0)
            {
                return null;
            }

            unusedRows = rows
                .Where(row => unused.Contains(new StructuredFormVersionReference(row.DefinitionId, row.VersionId)))
                .ToArray();

            dueIds = unusedRows
                .Where(row => EligibleAtUtc(row, nowUtc) is { } dueAtUtc && dueAtUtc <= nowUtc)
                .OrderBy(row => row.NextCheckAtUtc ?? row.CreatedAtUtc)
                .ThenBy(row => row.BindingId)
                .Select(row => row.BindingId)
                .Take(20)
                .ToArray();

            if (dueIds.Length > 0)
            {
                processedBindingId = await processor.ProcessCandidatesAsync(dueIds, cancellationToken);
                nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                if (processedBindingId is { } processedId && dueIds.Length == 1)
                {
                    refreshedProcessedRow = await reader.FindDeprecationScheduleAsync(processedId, nowUtc, cancellationToken);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"WhatsApp Flow deprecation round failed ({exception.GetType().Name}).");
        }

        if (processedBindingId is not null && dueIds.Length > 1)
        {
            return TimeSpan.Zero;
        }

        DateTime? earliestFuture = null;
        foreach (var current in unusedRows)
        {
            var row = processedBindingId is { } processedId && current.BindingId == processedId
                ? refreshedProcessedRow
                : current;
            if (row is null)
            {
                continue;
            }

            var eligibleAtUtc = EligibleAtUtc(row, nowUtc);
            if (eligibleAtUtc is null)
            {
                continue;
            }

            if (eligibleAtUtc.Value <= nowUtc)
            {
                if (processedBindingId is not null)
                {
                    return TimeSpan.Zero;
                }

                eligibleAtUtc = nowUtc.Add(FallbackRetryDelay);
            }

            if (earliestFuture is null || eligibleAtUtc.Value < earliestFuture.Value)
            {
                earliestFuture = eligibleAtUtc.Value;
            }
        }

        return earliestFuture is { } due ? due - nowUtc : null;
    }

    private static DateTime? EligibleAtUtc(WhatsAppFlowDeprecationScheduleRow row, DateTime nowUtc)
    {
        if (row.HasPendingReplies && !(row.OpenSessionExpiresAtUtc > nowUtc))
        {
            return null;
        }

        var due = nowUtc;
        if (row.LeaseExpiresAtUtc is { } lease && lease > due)
        {
            due = lease;
        }

        if (row.NextCheckAtUtc is { } next && next > due)
        {
            due = next;
        }

        if (row.OpenSessionExpiresAtUtc is { } session && session > due)
        {
            due = session;
        }

        return due;
    }
}
