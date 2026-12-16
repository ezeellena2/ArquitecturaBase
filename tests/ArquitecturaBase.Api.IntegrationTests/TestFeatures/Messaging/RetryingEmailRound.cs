using ArquitecturaBase.Application.Interfaces.Services;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

internal sealed class RetryingEmailRound : IEmailDeliveryRoundService
{
    private int _calls;
    internal int Calls => Volatile.Read(ref _calls);

    public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken) =>
        Task.FromResult<TimeSpan?>(Interlocked.Increment(ref _calls) switch
        {
            1 => throw new InvalidOperationException("Never persist provider text"),
            2 => TimeSpan.FromSeconds(2),
            3 => TimeSpan.Zero,
            _ => null,
        });
}
