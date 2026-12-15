using Hangfire;
using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// ADR 0039 (MW6): un job por reloj que el núcleo o un módulo opcional aporta con <c>TryAddEnumerable</c>. Ningún job recibe
/// argumentos con datos personales ni devuelve un valor (<see cref="Task"/>).
/// </summary>
internal interface IHangfireRecurringJob
{
    string JobId { get; }

    string CronExpression { get; }

    void Register(IRecurringJobManager manager, ScheduledJobPolicy policy);

    Task RunAsync(CancellationToken cancellationToken);
}
