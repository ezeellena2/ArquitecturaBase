using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Files;

/// <summary>MW6 (ADR 0039): limpieza de archivos privados huérfanos o vencidos en Hangfire.</summary>
internal sealed partial class PrivateFileCleanupJob(
    IServiceScopeFactory scopeFactory,
    ILogger<PrivateFileCleanupJob> logger)
    : ConfigurableHangfireJob<PrivateFileCleanupJob>(scopeFactory)
{
    public const string Id = "private-file-cleanup";

    public override string JobId => Id;

    public override string CronExpression => "15 * * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IPrivateFileCleanupService>().PurgeAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => CleanupFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Private file cleanup failed with {ExceptionType}.")]
    private static partial void CleanupFailed(ILogger logger, string exceptionType);
}
