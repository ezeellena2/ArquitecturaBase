using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed class PublicationWorkerLoggingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Form_publication_worker_logs_exception_type_without_exception_message()
    {
        const string secretMarker = "access_token=secret-value";
        await using var provider = new ServiceCollection()
            .AddSingleton<IFormPublicationDispatchService>(new ThrowingFormPublicationDispatch(secretMarker))
            .BuildServiceProvider();
        var logger = new FakeLogger<FormPublicationProcessor>();
        var processor = new FormPublicationProcessor(provider.GetRequiredService<IServiceScopeFactory>(), logger);

        await processor.ProcessNextAsync(null, Ct);

        var message = Assert.Single(logger.Collector.GetSnapshot()).Message;
        Assert.Contains(nameof(InvalidOperationException), message, StringComparison.Ordinal);
        Assert.DoesNotContain(secretMarker, message, StringComparison.Ordinal);
    }

    private sealed class ThrowingFormPublicationDispatch(string message) : IFormPublicationDispatchService
    {
        public Task<IReadOnlyList<Guid>> ListDueOperationIdsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(message);

        public Task<Result<FormPublicationWorkResponse?>> ReserveAsync(Guid? operationId, CancellationToken cancellationToken, bool channelSignaled = false) =>
            throw new InvalidOperationException(message);

        public Task<Result> CompleteAsync(FormPublicationWorkResponse work, IReadOnlyList<FormPublicationChannelProgress> progress,
            CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
