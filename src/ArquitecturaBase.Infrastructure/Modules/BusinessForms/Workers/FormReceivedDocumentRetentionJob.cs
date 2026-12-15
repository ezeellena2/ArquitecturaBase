using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

// The inbox's retention (task 7, F40, MW6): each hour in Hangfire, in a scope of its own, the documents whose deletion date passed go,
// batches one after another (IFormReceivedDocumentRetentionService); a failure logs only the exception type and sanitizes the error.
internal sealed partial class FormReceivedDocumentRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<FormReceivedDocumentRetentionJob> logger)
    : ConfigurableHangfireJob<FormReceivedDocumentRetentionJob>(scopeFactory)
{
    public const string Id = "form-received-document-retention";

    public override string JobId => Id;

    public override string CronExpression => "20 * * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IFormReceivedDocumentRetentionService>().PurgeExpiredAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => RetentionFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Received documents retention failed after {ExceptionType}.")]
    private static partial void RetentionFailed(ILogger logger, string exceptionType);
}
