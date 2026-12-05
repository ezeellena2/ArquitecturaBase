using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskClosedRequestRetentionServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Expired_closed_requests_are_deleted_while_unexpired_reopened_and_awaiting_confirmation_ones_stay()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;

        var expiredResolved = Closed("SOP-1", HelpdeskRequestType.Problem, now.AddDays(-91));
        var expiredDeleted = Deleted("SOP-2", now.AddDays(-90));
        var unexpired = Closed("SOP-3", HelpdeskRequestType.Problem, now.AddDays(-89));
        var reopened = Closed("SOP-4", HelpdeskRequestType.Problem, now.AddDays(-120));
        reopened.SyncTicket(HelpdeskTicketStatus.InProgress, [], now.AddDays(-10), now.AddDays(-10));

        var repository = new FakeRepository([expiredResolved, expiredDeleted, unexpired, reopened]);
        var settings = new FakeSettings(new HelpdeskSettingsResponse(100, 5, 90, 7, 1));
        var unitOfWork = new FakeUnitOfWork();
        var service = new HelpdeskClosedRequestRetentionService(repository, settings, unitOfWork, clock,
            NullLogger<HelpdeskClosedRequestRetentionService>.Instance);

        var result = await service.PurgeBatchAsync(Ct);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        Assert.Equal([expiredResolved.Id, expiredDeleted.Id], repository.Removed);
        Assert.Equal([unexpired.Id, reopened.Id], repository.Stored.Select(request => request.Id));
    }

    [Fact]
    public async Task When_retention_is_shorter_than_confirmation_an_unanswered_problem_waits_until_confirmation_expires()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var closedAt = clock.GetUtcNow().UtcDateTime;
        var unansweredProblem = Closed("SOP-10", HelpdeskRequestType.Problem, closedAt);
        var answeredProblem = Closed("SOP-11", HelpdeskRequestType.Problem, closedAt);
        var improvement = Closed("SOP-12", HelpdeskRequestType.Improvement, closedAt);

        Assert.True(answeredProblem.Confirm(answeredProblem.RequesterUserId!.Value, true, null, 7, closedAt.AddHours(1)).IsSuccess);
        var repository = new FakeRepository([unansweredProblem, answeredProblem, improvement]);
        // Retention = 3 days, confirmation window = 7 days.
        var settings = new FakeSettings(new HelpdeskSettingsResponse(100, 5, 3, 7, 1));
        var service = new HelpdeskClosedRequestRetentionService(repository, settings, new FakeUnitOfWork(), clock,
            NullLogger<HelpdeskClosedRequestRetentionService>.Instance);

        clock.Advance(TimeSpan.FromDays(4));
        Assert.True((await service.PurgeBatchAsync(Ct)).IsSuccess);
        // Improvement and answered problem expire at day 4; unanswered problem still awaits «¿Se arregló?».
        Assert.Equal([unansweredProblem.Id], repository.Stored.Select(request => request.Id));

        clock.Advance(TimeSpan.FromDays(3));
        Assert.True((await service.PurgeBatchAsync(Ct)).IsSuccess);
        Assert.Empty(repository.Stored);
    }

    [Fact]
    public async Task The_confirmation_window_comes_from_the_settings()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var unansweredProblem = Closed("SOP-20", HelpdeskRequestType.Problem, clock.GetUtcNow().UtcDateTime);
        var repository = new FakeRepository([unansweredProblem]);
        // Retention = 3 days, confirmation window = 5 days.
        var service = new HelpdeskClosedRequestRetentionService(repository, new FakeSettings(new HelpdeskSettingsResponse(100, 5, 3, 5, 1)),
            new FakeUnitOfWork(), clock, NullLogger<HelpdeskClosedRequestRetentionService>.Instance);

        clock.Advance(TimeSpan.FromDays(5).Subtract(TimeSpan.FromMinutes(1)));
        Assert.True((await service.PurgeBatchAsync(Ct)).IsSuccess);
        Assert.Equal([unansweredProblem.Id], repository.Stored.Select(request => request.Id));

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await service.PurgeBatchAsync(Ct)).IsSuccess);
        Assert.Empty(repository.Stored);
    }

    private static HelpdeskRequest Closed(string key, HelpdeskRequestType type, DateTime closedAtUtc)
    {
        var request = HelpdeskRequest.Create(type, "Pedido " + key, "Detalle.", Guid.CreateVersion7(), "Ana", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], closedAtUtc.AddHours(-2)).Value;
        request.RecordTicket(key);
        request.MarkReceived();
        request.SyncTicket(HelpdeskTicketStatus.Done, [], closedAtUtc, closedAtUtc);
        return request;
    }

    private static HelpdeskRequest Deleted(string key, DateTime deletedAtUtc)
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "Pedido " + key, "Detalle.", Guid.CreateVersion7(), "Ana", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], deletedAtUtc.AddHours(-2)).Value;
        request.RecordTicket(key);
        request.MarkReceived();
        request.MarkDeletedInJira(deletedAtUtc);
        return request;
    }

    private sealed class FakeSettings(HelpdeskSettingsResponse response) : IHelpdeskSettingsReader
    {
        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) => Task.FromResult(response);
    }

    private sealed class FakeRepository(List<HelpdeskRequest> stored) : IHelpdeskRequestRepository
    {
        public List<HelpdeskRequest> Stored { get; } = stored;
        public List<Guid> Removed { get; } = [];

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => Task.FromResult(false);
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc,
            int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<HelpdeskRequest>>([.. Stored
                .Where(request => request.IsClosed
                    && request.ClosedAtUtc is { } closedAt
                    && closedAt <= retentionCutoffUtc
                    && !(request.Origin != HelpdeskRequestOrigin.System
                        && request.Type == HelpdeskRequestType.Problem
                        && request.TicketStatus == HelpdeskTicketStatus.Done
                        && closedAt > confirmationCutoffUtc
                        && (request.ConfirmedAtUtc is null || request.ConfirmedAtUtc < closedAt)))
                .OrderBy(request => request.ClosedAtUtc)
                .Take(limit)]);

        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken)
        {
            foreach (var request in requests)
            {
                Removed.Add(request.Id);
                Stored.Remove(request);
            }

            return Task.CompletedTask;
        }

        public void Add(HelpdeskRequest request) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
