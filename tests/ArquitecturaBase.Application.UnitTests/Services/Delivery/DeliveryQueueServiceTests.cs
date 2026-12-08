using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Services.Delivery;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Delivery;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Services.Delivery;

public sealed class DeliveryQueueServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Claim_next_locks_only_the_channel_without_taking_the_retention_lock_or_purging_expired_rows()
    {
        var events = new List<string>();
        var unitOfWork = new FakeUnitOfWork(events);
        var repository = new RecordingDeliveryRepository(events, unitOfWork)
        {
            Next = QueuedDelivery.Create("email", "EmailMessage", "ciphertext", Now.UtcDateTime, Now.UtcDateTime.AddHours(1)),
        };
        var service = new DeliveryQueueService(repository, unitOfWork, new FakeTimeProvider(Now));

        var result = await service.ClaimNextAsync("email", ["EmailMessage"], TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(["lock:email", "get-next:email", "commit"], events);
    }

    [Fact]
    public async Task Purge_expired_takes_the_retention_lock_and_deletes_in_bounded_batches()
    {
        var events = new List<string>();
        var unitOfWork = new FakeUnitOfWork(events);
        var repository = new RecordingDeliveryRepository(events, unitOfWork, [DeliveryQueueService.ExpiredBatchSize, 12]);
        var service = new DeliveryQueueService(repository, unitOfWork, new FakeTimeProvider(Now));

        var result = await service.PurgeExpiredAsync(TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                "lock-retention", "delete-expired:500", "commit",
                "lock-retention", "delete-expired:500", "commit",
            ],
            events);
    }

    private sealed class RecordingDeliveryRepository(
        List<string> events,
        FakeUnitOfWork unitOfWork,
        IReadOnlyList<int>? deletedBatches = null) : IDeliveryRepository
    {
        private int _deleteCalls;

        public QueuedDelivery? Next { get; init; }

        public Task LockAsync(string channel, CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            Assert.True(unitOfWork.InTransaction);
            events.Add($"lock:{channel}");
            return Task.CompletedTask;
        }

        public Task LockRetentionAsync(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            Assert.True(unitOfWork.InTransaction);
            events.Add("lock-retention");
            return Task.CompletedTask;
        }

        public Task<QueuedDelivery?> GetNextAsync(
            string channel,
            IReadOnlyCollection<string> messageTypes,
            DateTime nowUtc,
            CancellationToken cancellationToken)
        {
            _ = messageTypes;
            _ = nowUtc;
            _ = cancellationToken;
            events.Add($"get-next:{channel}");
            return Task.FromResult(Next);
        }

        public Task<QueuedDelivery?> GetAsync(Guid id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<int> DeleteExpiredAsync(DateTime nowUtc, int batchSize, CancellationToken cancellationToken)
        {
            _ = nowUtc;
            _ = cancellationToken;
            events.Add($"delete-expired:{batchSize}");
            var count = deletedBatches is not null && _deleteCalls < deletedBatches.Count
                ? deletedBatches[_deleteCalls]
                : 0;
            _deleteCalls++;
            return Task.FromResult(count);
        }

        public void Remove(QueuedDelivery delivery) => events.Add($"remove:{delivery.Id}");
    }
}
