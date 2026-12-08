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
        bool progressed;
        DateTime nowUtc;
        IReadOnlyList<WhatsAppFlowDeprecationScheduleRow> rows;
        HashSet<StructuredFormVersionReference> unused;
        try
        {
            progressed = await processor.ProcessNextAsync(null, cancellationToken);
            nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            rows = await reader.ListDeprecationScheduleAsync(nowUtc, cancellationToken);
            if (rows.Count == 0)
            {
                return null;
            }

            var candidates = rows
                .Select(row => new StructuredFormVersionReference(row.DefinitionId, row.VersionId))
                .Distinct()
                .ToArray();
            unused = (await retirement.ListUnusedAsync(candidates, cancellationToken)).ToHashSet();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"WhatsApp Flow deprecation round failed ({exception.GetType().Name}).");
        }

        if (unused.Count == 0)
        {
            return null;
        }

        DateTime? earliestFuture = null;
        foreach (var row in rows.Where(row => unused.Contains(new StructuredFormVersionReference(row.DefinitionId, row.VersionId))))
        {
            var eligibleAtUtc = EligibleAtUtc(row, nowUtc);
            if (eligibleAtUtc is null)
            {
                continue;
            }

            if (eligibleAtUtc.Value <= nowUtc)
            {
                if (progressed)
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
