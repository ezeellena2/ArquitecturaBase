using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// JT37 / MW6 (ADR 0039): pasada diaria en Hangfire que borra de la app los pedidos cerrados vencidos, lote por lote en su
/// propio scope (<see cref="IHelpdeskClosedRequestRetentionService"/>), sin llamar a Jira. Se registra sólo con el módulo prendido.
/// </summary>
internal sealed partial class HelpdeskClosedRequestRetentionJob(
    IServiceScopeFactory scopes,
    ILogger<HelpdeskClosedRequestRetentionJob> logger)
    : ConfigurableHangfireJob<HelpdeskClosedRequestRetentionJob>(scopes)
{
    public const string Id = "helpdesk-closed-request-retention";

    public override string JobId => Id;

    public override string CronExpression => "45 2 * * *";

    protected override Task ExecuteAsync(CancellationToken cancellationToken) => RunCoreAsync(cancellationToken);

    protected override void OnFailure(string exceptionType) => LogRunFailed(logger, exceptionType);

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        while (await PurgeBatchInScopeAsync(cancellationToken) is { IsSuccess: true, Value: true })
        {
        }
    }

    private async Task<Result<bool>> PurgeBatchInScopeAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IHelpdeskClosedRequestRetentionService>().PurgeBatchAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Helpdesk closed request retention failed with {ExceptionType}; it runs again in the next round")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
