using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Lighthouse;

/// <summary>A job by the clock of a private module. The rehearsal only needs to see that it exists in its installation.</summary>
internal sealed partial class LighthouseReviewJob(IServiceScopeFactory scopeFactory, ILogger<LighthouseReviewJob> logger)
    : ConfigurableHangfireJob<LighthouseReviewJob>(scopeFactory)
{
    public const string Id = "lighthouse-review";

    public override string JobId => Id;

    public override string CronExpression => "20 5 * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISignalReviewService>().ReviewAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => LogRunFailed(exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lighthouse review failed with {ExceptionType}; it runs again on the next interval.")]
    private partial void LogRunFailed(string exceptionType);
}
