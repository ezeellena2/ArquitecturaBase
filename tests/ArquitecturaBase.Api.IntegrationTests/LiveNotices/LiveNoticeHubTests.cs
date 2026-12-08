using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Notifications;
using ArquitecturaBase.Infrastructure.LiveNotices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.LiveNotices;

public sealed class LiveNoticeHubTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Filters_notices_by_permission_explicit_users_and_combined_audience()
    {
        var harness = new HubHarness();
        var readerId = Guid.CreateVersion7();
        var outsiderId = Guid.CreateVersion7();
        var targetId = Guid.CreateVersion7();
        var entityId = Guid.CreateVersion7();

        await using var readerStream = harness.Hub.TryOpen(readerId, new HashSet<string>(["control.read"]), null).Value;
        await using var outsiderStream = harness.Hub.TryOpen(outsiderId, new HashSet<string>(), null).Value;
        await using var targetStream = harness.Hub.TryOpen(targetId, new HashSet<string>(), null).Value;

        await using var readerEnum = readerStream.Frames.GetAsyncEnumerator(Ct);
        await using var outsiderEnum = outsiderStream.Frames.GetAsyncEnumerator(Ct);
        await using var targetEnum = targetStream.Frames.GetAsyncEnumerator(Ct);

        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(readerEnum)).Kind);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(outsiderEnum)).Kind);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(targetEnum)).Kind);

        harness.Hub.Publish([
            LiveNotice.Permitted("control.thread", entityId),
            LiveNotice.ForUser("control.personal", targetId, entityId),
            LiveNotice.ForUserOrPermitted("control.shared", targetId, entityId),
        ]);

        var readerFirst = await NextAsync(readerEnum);
        var readerSecond = await NextAsync(readerEnum);
        Assert.Equal("control.thread", readerFirst.Notice!.Type);
        Assert.Equal(entityId, readerFirst.Notice.Id);
        Assert.Equal("control.shared", readerSecond.Notice!.Type);

        var targetFirst = await NextAsync(targetEnum);
        var targetSecond = await NextAsync(targetEnum);
        Assert.Equal("control.personal", targetFirst.Notice!.Type);
        Assert.Equal("control.shared", targetSecond.Notice!.Type);

        var outsiderPending = outsiderEnum.MoveNextAsync().AsTask();
        Assert.False(outsiderPending.IsCompleted);
        harness.Clock.Advance(TimeSpan.FromSeconds(25));
        Assert.True(await outsiderPending.WaitAsync(TimeSpan.FromSeconds(2), Ct));
        Assert.Equal(LiveNoticeFrameKind.Ping, outsiderEnum.Current.Kind);
    }

    [Fact]
    public async Task Sixth_connection_of_same_account_evicts_oldest_with_replaced_event()
    {
        var harness = new HubHarness(new LiveNoticesOptions { MaxConnectionsPerUser = 5, MaxConnectionsTotal = 20 });
        var userId = Guid.CreateVersion7();

        var streams = new List<LiveNoticeStreamResponse>();
        var enumerators = new List<IAsyncEnumerator<LiveNoticeFrame>>();
        try
        {
            for (var index = 0; index < 5; index++)
            {
                var opened = harness.Hub.TryOpen(userId, new HashSet<string>(), null);
                Assert.True(opened.IsSuccess);
                streams.Add(opened.Value);
                var enumerator = opened.Value.Frames.GetAsyncEnumerator(Ct);
                enumerators.Add(enumerator);
                Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(enumerator)).Kind);
            }

            Assert.Equal(5, harness.Hub.TotalConnections);

            var sixth = harness.Hub.TryOpen(userId, new HashSet<string>(), null);
            Assert.True(sixth.IsSuccess);
            streams.Add(sixth.Value);
            var sixthEnum = sixth.Value.Frames.GetAsyncEnumerator(Ct);
            enumerators.Add(sixthEnum);
            Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(sixthEnum)).Kind);

            var evictedFrame = await NextAsync(enumerators[0]);
            Assert.Equal(LiveNoticeFrameKind.Replaced, evictedFrame.Kind);
            Assert.False(await enumerators[0].MoveNextAsync());
            Assert.Equal(5, harness.Hub.TotalConnections);
        }
        finally
        {
            foreach (var enumerator in enumerators)
            {
                await enumerator.DisposeAsync();
            }

            foreach (var stream in streams)
            {
                await stream.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Exceeding_installation_total_connection_limit_returns_429_error()
    {
        var harness = new HubHarness(new LiveNoticesOptions
        {
            MaxConnectionsPerUser = 5,
            MaxConnectionsTotal = 2,
            LimitExceededRetryAfterSeconds = 7,
        });

        await using var first = harness.Hub.TryOpen(Guid.CreateVersion7(), new HashSet<string>(), null).Value;
        await using var second = harness.Hub.TryOpen(Guid.CreateVersion7(), new HashSet<string>(), null).Value;

        var third = harness.Hub.TryOpen(Guid.CreateVersion7(), new HashSet<string>(), null);

        Assert.True(third.IsFailure);
        Assert.Equal(LiveNoticeErrors.ConnectionLimitExceededCode, third.Error.Code);
        Assert.Equal(7, third.Error.Metadata!["retryAfter"]);
    }

    [Fact]
    public async Task Overflowing_connection_buffer_collapses_into_resync_without_blocking()
    {
        var harness = new HubHarness(new LiveNoticesOptions { ChannelCapacity = 8 });
        var userId = Guid.CreateVersion7();

        await using var stream = harness.Hub.TryOpen(userId, new HashSet<string>(["control.read"]), null).Value;
        await using var enumerator = stream.Frames.GetAsyncEnumerator(Ct);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(enumerator)).Kind);

        var burst = Enumerable.Range(0, 20)
            .Select(_ => LiveNotice.Permitted("control.thread", Guid.CreateVersion7()))
            .ToArray();
        harness.Hub.Publish(burst);

        var collapsed = await NextAsync(enumerator);
        Assert.Equal(LiveNoticeFrameKind.Resync, collapsed.Kind);

        var freshId = Guid.CreateVersion7();
        harness.Hub.Publish([LiveNotice.Permitted("control.thread", freshId)]);
        var recovered = await NextAsync(enumerator);
        Assert.Equal(LiveNoticeFrameKind.Notice, recovered.Kind);
        Assert.Equal(freshId, recovered.Notice!.Id);
    }

    [Fact]
    public async Task Refreshing_permissions_reloads_effective_grants_emits_system_permissions_and_disconnects_revoked_users()
    {
        var harness = new HubHarness();
        var userId = Guid.CreateVersion7();
        harness.Permissions.Grants[userId] = ["control.read"];

        await using var stream = harness.Hub.TryOpen(userId, new HashSet<string>(["control.read"]), null).Value;
        await using var enumerator = stream.Frames.GetAsyncEnumerator(Ct);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(enumerator)).Kind);

        harness.Permissions.Grants[userId] = [];
        await harness.Hub.RefreshPermissionsAsync(allUsers: false, [userId]);

        var systemNotice = await NextAsync(enumerator);
        Assert.Equal(LiveNoticeFrameKind.Notice, systemNotice.Kind);
        Assert.Equal(SystemLiveNotices.Permissions, systemNotice.Notice!.Type);
        Assert.Null(systemNotice.Notice.Id);

        harness.Hub.Publish([LiveNotice.Permitted("control.thread", Guid.CreateVersion7())]);
        var pingPending = enumerator.MoveNextAsync().AsTask();
        Assert.False(pingPending.IsCompleted);
        harness.Clock.Advance(TimeSpan.FromSeconds(25));
        Assert.True(await pingPending.WaitAsync(TimeSpan.FromSeconds(2), Ct));
        Assert.Equal(LiveNoticeFrameKind.Ping, enumerator.Current.Kind);

        harness.Hub.DisconnectUsers([userId]);
        Assert.False(await enumerator.MoveNextAsync());
    }

    [Fact]
    public async Task Stream_closes_automatically_when_token_expiration_is_reached()
    {
        var harness = new HubHarness(new LiveNoticesOptions { HeartbeatSeconds = 25 });
        var userId = Guid.CreateVersion7();
        var expiresAt = harness.Clock.GetUtcNow().AddSeconds(10);

        await using var stream = harness.Hub.TryOpen(userId, new HashSet<string>(), expiresAt).Value;
        await using var enumerator = stream.Frames.GetAsyncEnumerator(Ct);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(enumerator)).Kind);

        var moveNextTask = enumerator.MoveNextAsync().AsTask();
        Assert.False(moveNextTask.IsCompleted);

        harness.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.False(await moveNextTask.WaitAsync(TimeSpan.FromSeconds(2), Ct));
    }

    private static async Task<LiveNoticeFrame> NextAsync(IAsyncEnumerator<LiveNoticeFrame> enumerator)
    {
        Assert.True(await enumerator.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2), Ct));
        return enumerator.Current;
    }

    private sealed class HubHarness
    {
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        public MutablePermissionService Permissions { get; } = new();
        public FakeLogger<LiveNoticeHub> Logger { get; } = new();
        public LiveNoticeHub Hub { get; }

        public HubHarness(LiveNoticesOptions? options = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IPermissionService>(Permissions);
            var provider = services.BuildServiceProvider();

            var permissionCatalog = new PermissionCatalog([new ControlPermissionSource()]);
            var noticeCatalog = new LiveNoticeCatalog(permissionCatalog, [new ControlNoticeSource()]);

            Hub = new LiveNoticeHub(
                noticeCatalog,
                Options.Create(options ?? new LiveNoticesOptions()),
                provider.GetRequiredService<IServiceScopeFactory>(),
                Clock,
                Logger);
        }
    }

    private sealed class MutablePermissionService : IPermissionService
    {
        public Dictionary<Guid, IReadOnlyCollection<string>> Grants { get; } = [];

        public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Grants.TryGetValue(userId, out var set) ? set : (IReadOnlyCollection<string>)[]);

        public async Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
            (await GetPermissionsAsync(userId, cancellationToken)).Contains(permission, StringComparer.Ordinal);
    }

    private sealed class ControlPermissionSource : IPermissionCatalogSource
    {
        public IReadOnlyCollection<string> Codes => ["control.read"];
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => new Dictionary<string, IReadOnlyCollection<string>>();
        public string Area(string area) => "Control";
        public string Name(string code) => code;
        public string Description(string code) => code;
    }

    private sealed class ControlNoticeSource : ILiveNoticeTypeSource
    {
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions => new Dictionary<string, IReadOnlyCollection<string>>
        {
            ["control.thread"] = ["control.read"],
            ["control.personal"] = [],
            ["control.shared"] = ["control.read"],
        };
    }
}
