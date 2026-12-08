using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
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

public sealed class HelpdeskJoinServiceTests
{
    private const string ValidTraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("También me pasa al exportar.")]
    public async Task Optional_text_valid_screen_and_optional_trace_id_pass_validation(string? text)
    {
        var withoutTrace = await ValidateAsync(new JoinHelpdeskRequestRequest(text, "Formularios", "/forms/123", null));
        var withTrace = await ValidateAsync(new JoinHelpdeskRequestRequest(text, "Formularios", "/forms/123", ValidTraceId));
        var atLimit = await ValidateAsync(new JoinHelpdeskRequestRequest(new string('a', HelpdeskReply.MaxTextLength), "Formularios", "/forms", null));

        Assert.Null(withoutTrace);
        Assert.Null(withTrace);
        Assert.Null(atLimit);
    }

    [Fact]
    public async Task Overlong_or_unstorable_text_and_invalid_screen_or_trace_id_fail_validation_on_their_fields()
    {
        var tooLong = await ValidateAsync(new JoinHelpdeskRequestRequest(new string('a', HelpdeskReply.MaxTextLength + 1), "Formularios", "/forms", null));
        var unstorable = await ValidateAsync(new JoinHelpdeskRequestRequest("malo\0texto", "Formularios", "/forms", null));
        var badScreenName = await ValidateAsync(new JoinHelpdeskRequestRequest(null, "   ", "/forms", null));
        var badScreenPath = await ValidateAsync(new JoinHelpdeskRequestRequest(null, "Formularios", "/forms?x=1", null));
        var badTrace = await ValidateAsync(new JoinHelpdeskRequestRequest(null, "Formularios", "/forms", "no-es-trace"));

        Assert.Equal(["text"], Assert.IsType<ValidationError>(tooLong).Errors.Keys);
        Assert.Equal(["text"], Assert.IsType<ValidationError>(unstorable).Errors.Keys);
        Assert.Equal(["screenName"], Assert.IsType<ValidationError>(badScreenName).Errors.Keys);
        Assert.Equal(["screenPath"], Assert.IsType<ValidationError>(badScreenPath).Errors.Keys);
        Assert.Equal(["lastTraceId"], Assert.IsType<ValidationError>(badTrace).Errors.Keys);
    }

    [Fact]
    public async Task Joining_an_open_colleague_request_saves_follower_and_me_too_reply_in_one_boundary_and_wakes_the_worker()
    {
        var fixture = new Fixture("Bruno Pruebas", "bruno@example.com");
        var owner = Guid.CreateVersion7();
        var open = fixture.AddOpenRequest(owner);

        var result = await fixture.Service().JoinAsync(
            open.Id,
            new JoinHelpdeskRequestRequest("  Me pasa al filtrar  ", "Respuestas", "/forms/respuestas", ValidTraceId),
            Ct);

        Assert.True(result.IsSuccess);
        Assert.True(open.IsFollowedBy(fixture.UserId));
        var saved = Assert.Single(fixture.Replies.Added);
        Assert.Equal(
            (open.Id, "SOP-101", HelpdeskReplyKind.MeToo, fixture.UserId, "Bruno Pruebas", "bruno@example.com", "Respuestas", "/forms/respuestas", ValidTraceId, "abc1234", "Me pasa al filtrar"),
            (saved.RequestId, saved.TicketKey, saved.Kind, saved.AuthorUserId, saved.AuthorName, saved.AuthorEmail, saved.ScreenName, saved.ScreenPath, saved.LastTraceId, saved.AppVersion, saved.Text));
        Assert.Equal(
            (saved.Id, "requester", "Me pasa al filtrar", fixture.Time.GetUtcNow().UtcDateTime, "sending", "Bruno Pruebas", true, "meToo"),
            (result.Value.Id, result.Value.Author, result.Value.Text, result.Value.CreatedAtUtc, result.Value.State, result.Value.AuthorName, result.Value.IsMine, result.Value.Kind));
        Assert.Equal((1, 1, CommitPolicy.OnSuccess), (fixture.UnitOfWork.Transactions, fixture.UnitOfWork.Commits, fixture.UnitOfWork.LastPolicy));
        Assert.Equal(["outbox", "commit"], fixture.Events);
        Assert.Equal([new HelpdeskDispatchesPending()], fixture.Outbox.Published);
    }

    [Fact]
    public async Task An_account_without_a_name_joins_and_the_adhesion_comes_without_author_name()
    {
        var fixture = new Fixture(displayName: null, "sin-nombre@example.com");
        var open = fixture.AddOpenRequest(Guid.CreateVersion7());

        var result = await fixture.Service().JoinAsync(open.Id, ValidInput(), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("", Assert.Single(fixture.Replies.Added).AuthorName);
        Assert.Null(result.Value.AuthorName);
        Assert.DoesNotContain("authorName", System.Text.Json.JsonSerializer.Serialize(result.Value, System.Text.Json.JsonSerializerOptions.Web),
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_join_request_hides_the_text_the_screen_and_the_trace_id_when_logged()
    {
        var logged = new JoinHelpdeskRequestRequest("Me pasa al filtrar", "Respuestas", "/forms/respuestas", ValidTraceId).ToString();

        Assert.Equal("JoinHelpdeskRequestRequest { HasText = True, Content = [REDACTED] }", logged);
    }

    [Fact]
    public async Task Missing_or_unseeable_requests_return_not_found_and_own_closed_or_already_joined_requests_return_conflict()
    {
        var fixture = new Fixture("Bruno Pruebas", "bruno@example.com");
        var owner = Guid.CreateVersion7();
        var missing = await fixture.Service().JoinAsync(Guid.CreateVersion7(), ValidInput(), Ct);

        // Colleague without readall cannot see a resolved request -> 404 NotFound.
        var closedUnseeable = fixture.AddOpenRequest(owner, "SOP-102");
        closedUnseeable.SyncTicket(HelpdeskTicketStatus.Done, [], fixture.Time.GetUtcNow().UtcDateTime, fixture.Time.GetUtcNow().UtcDateTime);
        var unseeableResult = await fixture.Service().JoinAsync(closedUnseeable.Id, ValidInput(), Ct);

        // Own request -> 409 JoinOwn.
        var own = fixture.AddOpenRequest(fixture.UserId, "SOP-103");
        var ownResult = await fixture.Service().JoinAsync(own.Id, ValidInput(), Ct);

        // Second join -> 409 AlreadyJoined.
        var open = fixture.AddOpenRequest(owner, "SOP-104");
        Assert.True((await fixture.Service().JoinAsync(open.Id, ValidInput(), Ct)).IsSuccess);
        var secondResult = await fixture.Service().JoinAsync(open.Id, ValidInput(), Ct);

        // With readall, the resolved request CAN be seen, so joining returns 409 JoinNotOpen.
        fixture.Permissions.Permissions[fixture.UserId] = [HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll];
        var closedSeeableResult = await fixture.Service().JoinAsync(closedUnseeable.Id, ValidInput(), Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, missing.Error);
        Assert.Equal(HelpdeskRequestErrors.NotFound, unseeableResult.Error);
        Assert.Equal(HelpdeskRequestErrors.JoinOwn, ownResult.Error);
        Assert.Equal(HelpdeskRequestErrors.AlreadyJoined, secondResult.Error);
        Assert.Equal(HelpdeskRequestErrors.JoinNotOpen, closedSeeableResult.Error);
        Assert.Equal((ErrorType.Conflict, ErrorType.Conflict, ErrorType.Conflict),
            (ownResult.Error.Type, secondResult.Error.Type, closedSeeableResult.Error.Type));
    }

    [Fact]
    public async Task A_concurrent_duplicate_follower_constraint_is_translated_to_already_joined_without_notifying()
    {
        var fixture = new Fixture("Bruno Pruebas", "bruno@example.com");
        var open = fixture.AddOpenRequest(Guid.CreateVersion7(), "SOP-105");
        fixture.UnitOfWork.CommitFailure = new UniqueConstraintViolationException(
            "IX_HelpdeskRequestFollowers_RequestId_UserId",
            new InvalidOperationException("duplicate key"));

        var result = await fixture.Service().JoinAsync(open.Id, ValidInput(), Ct);

        Assert.Equal(HelpdeskRequestErrors.AlreadyJoined, result.Error);
        Assert.Equal(1, fixture.UnitOfWork.Rollbacks);
    }

    private static JoinHelpdeskRequestRequest ValidInput() => new(null, "Formularios", "/forms", null);

    private static Task<ValidationError?> ValidateAsync(JoinHelpdeskRequestRequest request) =>
        RequestValidators.For(new JoinHelpdeskRequestRequestValidator()).ValidateAsync(request, Ct);

    [Fact]
    public async Task Nobody_joins_a_system_request_not_even_who_reads_them_all()
    {
        var fixture = new Fixture("Bruno Pruebas", "bruno@example.com");
        fixture.Permissions.Permissions[fixture.UserId] = [HelpdeskPermissions.ReadAll];
        var system = HelpdeskRequest.CreateSystem("6f1c2b9e0a7d4c3b8e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5", "Worker",
            "System.TimeoutException", null, "abc1234", fixture.Time.GetUtcNow().UtcDateTime).Value;
        Assert.True(system.RecordTicket("SOP-77").IsSuccess);
        Assert.True(system.MarkReceived().IsSuccess);
        fixture.Requests.Add(system);

        var result = await fixture.Service().JoinAsync(system.Id, new JoinHelpdeskRequestRequest(null, "Formularios", "/forms/123", null), Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, result.Error);
        Assert.Empty(system.Followers);
    }

    private sealed class DefaultSettings : IHelpdeskSettingsReader
    {
        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) =>
            Task.FromResult(HelpdeskSettingsResponse.From(HelpdeskSettings.Create()));
    }

    private sealed class Fixture
    {
        public Fixture(string? displayName, string email)
        {
            UnitOfWork = new FakeUnitOfWork(Events);
            Outbox = new RecordingOutbox(UnitOfWork, Events);
            var user = Accounts.AddUser(email);
            Accounts.ArrangeAsync(accounts => accounts.SetDisplayNameAsync(user.Id, displayName, CancellationToken.None)).GetAwaiter().GetResult();
            UserId = user.Id;
            Permissions.Permissions[UserId] = [HelpdeskPermissions.Request];
        }

        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        public InMemoryUserAccounts Accounts { get; } = new();
        public FakePermissionService Permissions { get; } = new();
        public Guid UserId { get; }
        public FakeUnitOfWork UnitOfWork { get; }
        public RecordingOutbox Outbox { get; }
        public FakeReplies Replies { get; } = new();
        public List<HelpdeskRequest> Requests { get; } = [];

        public HelpdeskRequest AddOpenRequest(Guid requester, string ticketKey = "SOP-101")
        {
            var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "No pasa nada.", requester, "Ana Pruebas",
                "ana@example.com", "Pedidos", "/orders", null, "abc1234", [], Time.GetUtcNow().UtcDateTime).Value;
            Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
            Requests.Add(request);
            return request;
        }

        public HelpdeskJoinService Service() => new(
            RequestValidators.For(new JoinHelpdeskRequestRequestValidator()),
            new FakeCurrentUser { UserId = UserId },
            new HelpdeskReplyRecorder(Accounts, new FakeRequests(Requests), Replies, Time, new HelpdeskAccessPolicy(Permissions), new FixedVersion(),
                new DefaultSettings()),
            Outbox,
            UnitOfWork,
            NullLogger<HelpdeskJoinService>.Instance);
    }

    private sealed class RecordingOutbox(FakeUnitOfWork unitOfWork, List<string> events) : IMessageOutbox
    {
        public List<object> Published { get; } = [];

        public void Publish<TMessage>(TMessage message)
            where TMessage : class
        {
            if (!unitOfWork.InTransaction) throw new InvalidOperationException("A message is published inside a unit of work (ADR 0039).");
            Published.Add(message);
            events.Add("outbox");
        }

        public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
            where TMessage : class => throw new NotSupportedException();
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
            throw new NotSupportedException();

        public Task<bool> ExistsRecurredSinceAsync(Guid requestId, DateTime? sinceUtc, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> ExistsUnsentAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRequests(List<HelpdeskRequest> requests) : IHelpdeskRequestRepository
    {
        public void Add(HelpdeskRequest request) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(requests.SingleOrDefault(request => request.Id == requestId));
        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
