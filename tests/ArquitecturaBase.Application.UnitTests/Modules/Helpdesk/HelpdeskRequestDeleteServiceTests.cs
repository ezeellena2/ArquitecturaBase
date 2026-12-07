using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskRequestDeleteServiceTests
{
    private static readonly DateTime CreatedAt = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deleting_a_closed_own_request_locks_and_removes_it_in_a_single_transaction()
    {
        var userId = Guid.CreateVersion7();
        var request = Closed(userId);
        var events = new List<string>();
        var unitOfWork = new FakeUnitOfWork(events);
        var repository = new FakeRepository([request], events);
        var replies = new FakeReplies();
        var service = new HelpdeskRequestDeleteService(repository, replies, new FakeCurrentUser { UserId = userId },
            new FakePermissionService(), unitOfWork, NullLogger<HelpdeskRequestDeleteService>.Instance);

        var result = await service.DeleteAsync(request.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, unitOfWork.Transactions);
        Assert.Equal(CommitPolicy.OnSuccess, unitOfWork.LastPolicy);
        Assert.Equal([$"lock:{request.Id}", $"remove:{request.Id}", "commit"], events);
    }

    [Fact]
    public async Task An_open_or_foreign_or_missing_request_is_rejected_without_removing_anything()
    {
        var ownerId = Guid.CreateVersion7();
        var outsiderId = Guid.CreateVersion7();
        var adminId = Guid.CreateVersion7();
        var open = Open(ownerId);
        var closed = Closed(ownerId);
        var events = new List<string>();
        var repository = new FakeRepository([open, closed], events);
        var replies = new FakeReplies();
        var permissions = new FakePermissionService();
        permissions.Permissions[adminId] = [HelpdeskPermissions.Delete];

        var missing = await CreateService(ownerId).DeleteAsync(Guid.CreateVersion7(), Ct);
        var foreignOpen = await CreateService(outsiderId).DeleteAsync(open.Id, Ct);
        var foreignClosed = await CreateService(outsiderId).DeleteAsync(closed.Id, Ct);
        var ownOpen = await CreateService(ownerId).DeleteAsync(open.Id, Ct);
        var adminClosed = await CreateService(adminId).DeleteAsync(closed.Id, Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, missing.Error);
        Assert.Equal(HelpdeskRequestErrors.NotFound, foreignOpen.Error);
        Assert.Equal(HelpdeskRequestErrors.NotFound, foreignClosed.Error);
        Assert.Equal(HelpdeskRequestErrors.NotClosed, ownOpen.Error);
        Assert.True(adminClosed.IsSuccess);
        Assert.Equal([closed.Id], repository.Removed);

        HelpdeskRequestDeleteService CreateService(Guid actorId) => new(
            repository, replies, new FakeCurrentUser { UserId = actorId }, permissions, new FakeUnitOfWork(events),
            NullLogger<HelpdeskRequestDeleteService>.Instance);
    }

    [Fact]
    public async Task A_resolved_request_with_an_unsent_reply_conflicts_while_a_deleted_in_jira_one_is_removed()
    {
        var ownerId = Guid.CreateVersion7();
        var outsiderId = Guid.CreateVersion7();
        var resolved = Closed(ownerId);
        var deleted = Open(ownerId);
        deleted.MarkDeletedInJira(CreatedAt.AddHours(2));
        var events = new List<string>();
        var repository = new FakeRepository([resolved, deleted], events);
        var replies = new FakeReplies { UnsentRequestIds = { resolved.Id, deleted.Id } };
        var permissions = new FakePermissionService();

        var outsiderAttempt = await CreateService(outsiderId).DeleteAsync(resolved.Id, Ct);
        var resolvedAttempt = await CreateService(ownerId).DeleteAsync(resolved.Id, Ct);
        var deletedAttempt = await CreateService(ownerId).DeleteAsync(deleted.Id, Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, outsiderAttempt.Error);
        Assert.Equal(HelpdeskRequestErrors.ReplyPending, resolvedAttempt.Error);
        Assert.True(deletedAttempt.IsSuccess);
        Assert.Equal([deleted.Id], repository.Removed);

        HelpdeskRequestDeleteService CreateService(Guid actorId) => new(
            repository, replies, new FakeCurrentUser { UserId = actorId }, permissions, new FakeUnitOfWork(events),
            NullLogger<HelpdeskRequestDeleteService>.Instance);
    }

    private static HelpdeskRequest Open(Guid requesterId)
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Detalle.", requesterId,
            "Ana Pruebas", "ana@example.com", "Formularios", "/forms", null, "abc1234", [], CreatedAt).Value;
        request.RecordTicket("SOP-99");
        request.MarkReceived();
        return request;
    }

    private static HelpdeskRequest Closed(Guid requesterId)
    {
        var request = Open(requesterId);
        request.SyncTicket(HelpdeskTicketStatus.Done, [], CreatedAt.AddHours(1), CreatedAt.AddHours(1));
        return request;
    }

    private sealed class FakeRepository(List<HelpdeskRequest> stored, List<string> events) : IHelpdeskRequestRepository
    {
        public List<Guid> Removed { get; } = [];

        public void Add(HelpdeskRequest request) => throw new NotSupportedException();

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(stored.SingleOrDefault(request => request.Id == requestId));

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task LockAsync(Guid requestId, CancellationToken cancellationToken)
        {
            events.Add($"lock:{requestId}");
            return Task.CompletedTask;
        }

        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken)
        {
            Removed.Add(request.Id);
            stored.Remove(request);
            events.Add($"remove:{request.Id}");
            return Task.CompletedTask;
        }

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeReplies : IHelpdeskReplyRepository
    {
        public HashSet<Guid> UnsentRequestIds { get; } = [];

        public void Add(HelpdeskReply reply) => throw new NotSupportedException();
        public Task<HelpdeskReply?> GetAsync(Guid replyId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskReply?> GetForDispatchAsync(Guid replyId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsRecurredSinceAsync(Guid requestId, DateTime? sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsUnsentAsync(Guid requestId, CancellationToken cancellationToken) => Task.FromResult(UnsentRequestIds.Contains(requestId));
    }
}
