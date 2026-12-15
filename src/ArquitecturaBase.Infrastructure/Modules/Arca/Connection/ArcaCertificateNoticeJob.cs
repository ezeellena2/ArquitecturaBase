using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Infrastructure.Jobs;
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
    : ConfigurableHangfireJob<ArcaCertificateNoticeJob>(scopeFactory)
{
    public const string Id = "arca-certificate-notice";

    public override string JobId => Id;

    public override string CronExpression => "5 * * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IArcaCertificateNoticeService>().NotifyAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => LogRunFailed(exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The ARCA certificate expiry notice failed with {ExceptionType}; it runs again on the next interval.")]
    private partial void LogRunFailed(string exceptionType);
}
