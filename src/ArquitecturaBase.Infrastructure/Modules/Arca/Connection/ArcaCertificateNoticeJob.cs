using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Connection;

/// <summary>
/// RC7-B / MW6 (ADR 0039): corre cada hora en Hangfire el aviso de vencimiento del certificado de ARCA, cada vez en su scope.
/// El lock de la conexión y la marca del certificado hacen que salga una sola vez.
/// </summary>
internal sealed partial class ArcaCertificateNoticeJob(
    IServiceScopeFactory scopeFactory,
    ILogger<ArcaCertificateNoticeJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "arca-certificate-notice";

    public string JobId => Id;

    public string CronExpression => "5 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<ArcaCertificateNoticeJob>(
            JobId,
            job => job.RunAsync(CancellationToken.None),
            CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            async ct =>
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IArcaCertificateNoticeService>().NotifyAsync(ct);
            },
            LogRunFailed,
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The ARCA certificate expiry notice failed with {ExceptionType}; it runs again on the next interval.")]
    private partial void LogRunFailed(string exceptionType);
}
