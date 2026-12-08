using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// F40 / MW6: the inbox purge runs as an hourly Hangfire job in its own scope; a failed round logs and rethrows only the exception
// type without leaking third-party data, and the next round still succeeds.
public sealed class FormReceivedDocumentRetentionBackgroundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_job_purges_in_its_own_scope_sanitizes_failures_and_succeeds_on_the_next_round()
    {
        var purge = new CountingPurge();
        await using var provider = new ServiceCollection()
            .AddSingleton(purge)
            .AddScoped<IFormReceivedDocumentRetentionService>(services => services.GetRequiredService<CountingPurge>())
            .BuildServiceProvider();
        var logger = new FakeLogger<FormReceivedDocumentRetentionJob>();
        var job = new FormReceivedDocumentRetentionJob(provider.GetRequiredService<IServiceScopeFactory>(), logger);

        await job.RunAsync(Ct);
        Assert.Equal(1, purge.Calls);

        var sanitized = await Assert.ThrowsAsync<SanitizedJobException>(() => job.RunAsync(Ct));
        Assert.Equal(nameof(InvalidOperationException), sanitized.ExceptionType);
        Assert.DoesNotContain("private-purge-data", sanitized.Message, StringComparison.Ordinal);
        Assert.Null(sanitized.InnerException);

        var logged = Assert.Single(logger.Collector.GetSnapshot());
        Assert.DoesNotContain("private-purge-data", logged.Message, StringComparison.Ordinal);

        await job.RunAsync(Ct);
        Assert.Equal(3, purge.Calls);
    }

    private sealed class CountingPurge : IFormReceivedDocumentRetentionService
    {
        public int Calls { get; private set; }

        public Task<Result> PurgeExpiredAsync(CancellationToken cancellationToken)
        {
            var number = ++Calls;
            if (number == 2)
            {
                throw new InvalidOperationException("private-purge-data");
            }

            return Task.FromResult(Result.Success());
        }
    }
}
