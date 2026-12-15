using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

internal sealed partial class FormDraftRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<FormDraftRetentionJob> logger)
    : ConfigurableHangfireJob<FormDraftRetentionJob>(scopeFactory)
{
    public const string Id = "form-draft-retention";

    public override string JobId => Id;

    public override string CronExpression => "*/15 * * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFormDraftRetentionService>().PurgeExpiredResultsAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => RetentionFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Form draft result retention failed after {ExceptionType}.")]
    private static partial void RetentionFailed(ILogger logger, string exceptionType);
}
