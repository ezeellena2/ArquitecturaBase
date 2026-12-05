using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// El alta de la respuesta de quien pidió: valida antes del límite, sólo el pedido propio existe (404) y con su ticket (409), la
/// guarda «Enviando» en un solo límite y despierta al worker después del commit, y sólo si guardó.
/// </summary>
public sealed class HelpdeskReplyServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_reply_to_my_request_with_a_ticket_is_saved_sending_in_one_boundary_and_wakes_the_worker_after_the_commit()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest(fixture.UserId, "SOP-9");

        var result = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest("  Gracias, quedo atenta  "), Ct);

        Assert.True(result.IsSuccess);
        var saved = Assert.Single(fixture.Replies.Added);
        Assert.Equal((saved.Id, "requester", "Gracias, quedo atenta", fixture.Time.GetUtcNow().UtcDateTime, "sending"),
            (result.Value.Id, result.Value.Author, result.Value.Text, result.Value.CreatedAtUtc, result.Value.State));
        Assert.Equal((request.Id, "SOP-9", "Ana Pruebas", HelpdeskReplyState.Sending), (saved.RequestId, saved.TicketKey, saved.AuthorName, saved.State));
        Assert.Equal((1, 1, CommitPolicy.OnSuccess), (fixture.UnitOfWork.Transactions, fixture.UnitOfWork.Commits, fixture.UnitOfWork.LastPolicy));
        Assert.Equal(["commit", "notify"], fixture.Events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task A_missing_text_is_a_validation_error_that_opens_no_boundary_and_wakes_nobody(string? text)
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest(fixture.UserId, "SOP-9");

        var result = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest(text), Ct);

        Assert.IsType<ValidationError>(result.Error);
        Assert.Equal((0, 0), (fixture.UnitOfWork.Transactions, fixture.Replies.Added.Count));
        Assert.Empty(fixture.Events);
    }

    [Fact]
    public async Task A_text_over_the_limit_is_a_validation_error_and_one_at_the_limit_is_saved()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest(fixture.UserId, "SOP-9");

        var over = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest(new string('a', HelpdeskReply.MaxTextLength + 1)), Ct);
        var exact = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest(new string('a', HelpdeskReply.MaxTextLength)), Ct);

        Assert.IsType<ValidationError>(over.Error);
        Assert.True(exact.IsSuccess);
        Assert.Single(fixture.Replies.Added);
    }

    [Fact]
    public async Task A_missing_request_and_one_of_someone_else_are_not_found_and_save_nothing()
    {
        var fixture = new Fixture();
        var foreign = fixture.AddRequest(Guid.CreateVersion7(), "SOP-10");

        var missing = await fixture.Service().CreateAsync(Guid.CreateVersion7(), new ReplyToHelpdeskRequestRequest("Hola"), Ct);
        var other = await fixture.Service().CreateAsync(foreign.Id, new ReplyToHelpdeskRequestRequest("Hola"), Ct);

        Assert.Equal((HelpdeskRequestErrors.NotFound, HelpdeskRequestErrors.NotFound), (missing.Error, other.Error));
        Assert.Empty(fixture.Replies.Added);
        Assert.Empty(fixture.Events);
    }

    [Fact]
    public async Task A_follower_replies_with_their_account_name_and_marks_the_message_as_mine()
    {
        var fixture = new Fixture("Bruno Pruebas");
        var owner = Guid.CreateVersion7();
        var request = fixture.AddRequest(owner, "SOP-15");
        Assert.True(request.MarkReceived().IsSuccess);
        Assert.True(request.Join(fixture.UserId, "Bruno Anterior", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null,
            fixture.Time.GetUtcNow().UtcDateTime).IsSuccess);

        var result = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest("Yo también puedo aportar"), Ct);

        Assert.True(result.IsSuccess);
        var saved = Assert.Single(fixture.Replies.Added);
        Assert.Equal((fixture.UserId, "Bruno Pruebas", HelpdeskReplyKind.Reply, true),
            (saved.AuthorUserId, saved.AuthorName, saved.Kind, result.Value.IsMine));
        Assert.Equal("Bruno Pruebas", result.Value.AuthorName);
        Assert.Equal(["commit", "notify"], fixture.Events);
    }

    [Fact]
    public async Task An_account_without_a_name_replies_and_the_reply_comes_without_author_name()
    {
        var fixture = new Fixture(displayName: null);
        var request = fixture.AddRequest(fixture.UserId, "SOP-9");

        var result = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest("Gracias"), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("", Assert.Single(fixture.Replies.Added).AuthorName);
        Assert.Null(result.Value.AuthorName);
    }

    [Fact]
    public async Task A_request_without_its_ticket_yet_answers_conflict_and_saves_nothing()
    {
        var fixture = new Fixture();
        var request = fixture.AddRequest(fixture.UserId, ticketKey: null);

        var result = await fixture.Service().CreateAsync(request.Id, new ReplyToHelpdeskRequestRequest("Hola"), Ct);

        Assert.Equal(HelpdeskReplyErrors.TicketMissing, result.Error);
        Assert.Empty(fixture.Replies.Added);
        Assert.Empty(fixture.Events);
    }

    private sealed class Fixture
    {
        public Fixture(string? displayName = "Ana Pruebas")
        {
            UnitOfWork = new FakeUnitOfWork(Events);
            Signal = new RecordingSignal(Events);
            var user = Accounts.AddUser("persona@example.com");
            Accounts.ArrangeAsync(accounts => accounts.SetDisplayNameAsync(user.Id, displayName, CancellationToken.None)).GetAwaiter().GetResult();
            UserId = user.Id;
        }

        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        public InMemoryUserAccounts Accounts { get; } = new();
        public Guid UserId { get; }
        public FakeUnitOfWork UnitOfWork { get; }
        public RecordingSignal Signal { get; }
        public FakeReplies Replies { get; } = new();
        public List<HelpdeskRequest> Requests { get; } = [];

        public HelpdeskRequest AddRequest(Guid requester, string? ticketKey)
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", requester, "Ana Pruebas",
                "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], Time.GetUtcNow().UtcDateTime).Value;
            if (ticketKey is not null) Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            Requests.Add(request);
            return request;
        }

        public HelpdeskReplyService Service() => new(
            RequestValidators.For(new ReplyToHelpdeskRequestRequestValidator()),
            new FakeCurrentUser { UserId = UserId },
            new HelpdeskReplyRecorder(Accounts, new FakeRequests(Requests), Replies, Time, new HelpdeskAccessPolicy(new FakePermissionService()),
                new FixedVersion()),
            Signal,
            UnitOfWork,
            NullLogger<HelpdeskReplyService>.Instance);
    }

    private sealed class RecordingSignal(List<string> events) : IHelpdeskDispatchSignal
    {
        public void Notify() => events.Add("notify");
    }

    private sealed class FixedVersion : IHelpdeskAppVersion
    {
        public string Version => "abc1234";
    }

    private sealed class FakeReplies : IHelpdeskReplyRepository
    {
        public List<HelpdeskReply> Added { get; } = [];

        public void Add(HelpdeskReply reply) => Added.Add(reply);

        public Task<HelpdeskReply?> GetAsync(Guid replyId, CancellationToken cancellationToken) =>
            Task.FromResult(Added.SingleOrDefault(reply => reply.Id == replyId));

        public Task<HelpdeskReply?> GetForDispatchAsync(Guid replyId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not dispatch.");
    }

    private sealed class FakeRequests(List<HelpdeskRequest> requests) : IHelpdeskRequestRepository
    {
        public void Add(HelpdeskRequest request) => throw new NotSupportedException("A reply does not add requests.");

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(requests.SingleOrDefault(request => request.Id == requestId));

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A reply does not dispatch requests.");

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A reply does not apply queries.");

        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A reply does not delete requests.");

        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("A reply does not delete requests.");

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
