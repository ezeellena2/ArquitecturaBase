using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Services.Notifications;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Notifications;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Application.UnitTests.Services.Notifications;

public sealed class LiveNoticeServiceTests
{
    private readonly InMemoryUserAccounts _accounts = new();
    private readonly StubPermissionService _permissions = new();
    private readonly CapturingLiveNoticeHub _hub = new();
    private readonly FakeLogger<LiveNoticeService> _logger = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Opens_stream_with_effective_permissions_and_session_expiration()
    {
        var user = _accounts.AddUser("operador@example.com");
        var expiresAt = new DateTimeOffset(2026, 12, 8, 16, 0, 0, TimeSpan.Zero);
        _permissions.Permissions[user.Id] = ["users.read", "roles.read"];

        var result = await Service(user.Id, expiresAt).OpenAsync(null, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(user.Id, _hub.LastUserId);
        Assert.Equal(expiresAt, _hub.LastExpiresAtUtc);
        Assert.Equal(["roles.read", "users.read"], _hub.LastPermissions!.Order(StringComparer.Ordinal));
        Assert.Equal(["Handling OpenLiveNotices", "Handled OpenLiveNotices"],
            _logger.Collector.GetSnapshot().Select(record => record.Message));
        await result.Value.DisposeAsync();
    }

    [Fact]
    public async Task Anonymous_or_deleted_or_inactive_user_returns_not_found_without_opening_hub_slot()
    {
        var inactive = _accounts.AddUser("inactivo@example.com", isActive: false);

        var anonymousResult = await Service(userId: null).OpenAsync(null, Ct);
        var unknownResult = await Service(Guid.CreateVersion7()).OpenAsync(null, Ct);
        var inactiveResult = await Service(inactive.Id).OpenAsync(null, Ct);

        Assert.Equal(UserErrors.NotFoundCode, anonymousResult.Error.Code);
        Assert.Equal(UserErrors.NotFoundCode, unknownResult.Error.Code);
        Assert.Equal(UserErrors.NotFoundCode, inactiveResult.Error.Code);
        Assert.Null(_hub.LastUserId);
    }

    [Fact]
    public async Task A_full_hub_answers_before_reading_the_account_or_its_permissions()
    {
        _hub.Full = LiveNoticeErrors.TooManyConnections(5);

        // M14: every attempt the hub turned away used to read the account and its permissions first. Now an unknown account
        // at a full hub gets 429, not 404: nothing was read before checking the room.
        var result = await Service(Guid.CreateVersion7()).OpenAsync(null, Ct);

        Assert.Equal(LiveNoticeErrors.ConnectionLimitExceededCode, result.Error.Code);
        Assert.Equal(0, _permissions.Reads);
        Assert.Null(_hub.LastUserId);
    }

    [Fact]
    public async Task Propagates_connection_limit_failure_from_hub()
    {
        var user = _accounts.AddUser("operador@example.com");
        _hub.NextFailure = LiveNoticeErrors.TooManyConnections(5);

        var result = await Service(user.Id).OpenAsync(null, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(LiveNoticeErrors.ConnectionLimitExceededCode, result.Error.Code);
    }

    private LiveNoticeService Service(Guid? userId, DateTimeOffset? expiresAtUtc = null) =>
        new(new StubCurrentUser(userId, expiresAtUtc), _accounts, _permissions, _hub, _logger);

    private sealed class StubCurrentUser(Guid? userId, DateTimeOffset? sessionExpiresAtUtc) : ICurrentUser
    {
        public Guid? UserId => userId;
        public bool IsAuthenticated => userId is not null;
        public DateTimeOffset? SessionExpiresAtUtc => sessionExpiresAtUtc;
    }

    private sealed class StubPermissionService : IPermissionService
    {
        public Dictionary<Guid, IReadOnlyCollection<string>> Permissions { get; } = [];
        public int Reads { get; private set; }

        public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Permissions.TryGetValue(userId, out var granted) ? granted : (IReadOnlyCollection<string>)[]);
        }

        public async Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
            (await GetPermissionsAsync(userId, cancellationToken)).Contains(permission, StringComparer.Ordinal);
    }

    private sealed class CapturingLiveNoticeHub : ILiveNoticeHub
    {
        public Guid? LastUserId { get; private set; }
        public IReadOnlySet<string>? LastPermissions { get; private set; }
        public DateTimeOffset? LastExpiresAtUtc { get; private set; }
        public Error? NextFailure { get; set; }
        public Error? Full { get; set; }

        public Result CheckCapacity(Guid userId) => Full is { } error ? error : Result.Success();

        public Result<LiveNoticeStreamResponse> TryOpen(
            Guid userId,
            IReadOnlySet<string> effectivePermissions,
            DateTimeOffset? sessionExpiresAtUtc,
            LiveNoticeResumePoint? resumeFrom = null)
        {
            LastUserId = userId;
            LastPermissions = effectivePermissions;
            LastExpiresAtUtc = sessionExpiresAtUtc;

            if (NextFailure is { } error)
            {
                return error;
            }

            return new LiveNoticeStreamResponse(EmptyFramesAsync(), AsyncNoopDisposable.Instance);
        }

        private static async IAsyncEnumerable<LiveNoticeFrame> EmptyFramesAsync()
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class AsyncNoopDisposable : IAsyncDisposable
    {
        public static readonly AsyncNoopDisposable Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
