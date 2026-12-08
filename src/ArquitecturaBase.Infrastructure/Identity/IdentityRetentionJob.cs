using System.Globalization;
using ArquitecturaBase.Application.Configuration.Auth;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Identity;

/// <summary>
/// N16 / MW6 (ADR 0039): retención de los datos del ingreso y poda de OpenIddict como job recurrente de Hangfire. Cada lote y
/// cada tramo corre en su propio scope y su propia transacción; si otra copia tiene el lock de la retención, la corrida
/// termina sin esperar.
/// </summary>
internal sealed partial class IdentityRetentionJob(
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityRetentionOptions> options,
    ILogger<IdentityRetentionJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "identity-retention";

    public string JobId => Id;

    public string CronExpression =>
        options.Value.IntervalHours >= 24
            ? "0 0 * * *"
            : string.Create(CultureInfo.InvariantCulture, $"0 */{Math.Clamp(options.Value.IntervalHours, 1, 23)} * * *");

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<IdentityRetentionJob>(
            JobId,
            job => job.RunAsync(CancellationToken.None),
            CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            RunCoreAsync,
            exceptionType => LogRunFailed(logger, exceptionType),
            cancellationToken);

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        while (await InScopeAsync(service => service.PurgeBatchAsync(cancellationToken)) is { IsSuccess: true, Value: true })
        {
        }

        DateTime? from = null;
        do
        {
            var tranche = await InScopeAsync(service => service.PruneSessionsTrancheAsync(from, cancellationToken));
            from = tranche.IsSuccess ? tranche.Value : null;
        }
        while (from is not null);
    }

    private async Task<Result<T>> InScopeAsync<T>(Func<IIdentityRetentionService, Task<Result<T>>> step)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await step(scope.ServiceProvider.GetRequiredService<IIdentityRetentionService>());
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Identity retention failed with {ExceptionType}; it runs again in the next round")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
