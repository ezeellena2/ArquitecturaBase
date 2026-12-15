using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>MW6 (ADR 0039): job diario de Hangfire para vaciar el texto vencido de los mensajes y sesiones de WhatsApp.</summary>
internal sealed partial class WhatsAppMessageRetentionJob(
    IServiceScopeFactory scopeFactory,
    WhatsAppMessageRetentionService retention,
    ILogger<WhatsAppMessageRetentionJob> logger)
    : ConfigurableHangfireJob<WhatsAppMessageRetentionJob>(scopeFactory)
{
    public const string Id = "whatsapp-message-retention";

    public override string JobId => Id;

    public override string CronExpression => "30 2 * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken) =>
        _ = await retention.ClearExpiredTextsAsync(cancellationToken);

    protected override void OnFailure(string exceptionType) => LogRunFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "The WhatsApp message retention failed with {ExceptionType}; it runs again in the next round")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
