namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>Sin plazo no hay fuente. Un plazo futuro duerme el cron hasta que llegue la señal durable.</summary>
internal interface IRecurringJobDemand
{
    Task<DateTime?> FindNextUtcAsync(DateTime nowUtc, CancellationToken cancellationToken);
}

internal sealed record ScheduleInput(Type Entity);
