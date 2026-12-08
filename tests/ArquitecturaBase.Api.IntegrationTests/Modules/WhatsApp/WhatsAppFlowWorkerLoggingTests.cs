using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppFlowWorkerLoggingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Flow_worker_logs_exception_type_without_exception_message()
    {
        const string secretMarker = "access_token=secret-value";
        await using var provider = new ServiceCollection()
            .AddSingleton<IWhatsAppFlowDispatchService>(new ThrowingWhatsAppFlowDispatch(secretMarker))
            .BuildServiceProvider();
        var logger = new FakeLogger<WhatsAppFlowProcessor>();
        var processor = new WhatsAppFlowProcessor(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, logger);

        await processor.ProcessNextAsync(null, Ct);

        var message = Assert.Single(logger.Collector.GetSnapshot()).Message;
        Assert.Contains(nameof(InvalidOperationException), message, StringComparison.Ordinal);
        Assert.DoesNotContain(secretMarker, message, StringComparison.Ordinal);
    }

    private sealed class ThrowingWhatsAppFlowDispatch(string message) : IWhatsAppFlowDispatchService
    {
        public Task<IReadOnlyList<Guid>> ListDueOperationIdsAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(message);

        public Task<Result<WhatsAppFlowWorkResponse?>> ReserveAsync(Guid? operationId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(message);

        public Task<Result> MarkEffectStartedAsync(WhatsAppFlowWorkResponse work, CancellationToken cancellationToken) =>
            throw new NotImplementedException();

        public Task<Result> CompleteEffectAsync(WhatsAppFlowWorkResponse work, WhatsAppFlowEffectResponse response,
            CancellationToken cancellationToken) => throw new NotImplementedException();

        public Task<Result> CompleteVerificationAsync(WhatsAppFlowWorkResponse work, WhatsAppFlowVerificationResponse response,
            CancellationToken cancellationToken) => throw new NotImplementedException();
    }
}
