using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>MW6 (ADR 0039): job diario de Hangfire para vaciar el texto vencido de los mensajes y sesiones de WhatsApp.</summary>
internal sealed partial class WhatsAppMessageRetentionJob(
    WhatsAppMessageRetentionService retention,
    ILogger<WhatsAppMessageRetentionJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "whatsapp-message-retention";

    public string JobId => Id;

    public string CronExpression => "30 2 * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<WhatsAppMessageRetentionJob>(
            JobId,
            job => job.RunAsync(CancellationToken.None),
            CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            async ct => { _ = await retention.ClearExpiredTextsAsync(ct); },
            exceptionType => LogRunFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "The WhatsApp message retention failed with {ExceptionType}; it runs again in the next round")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
