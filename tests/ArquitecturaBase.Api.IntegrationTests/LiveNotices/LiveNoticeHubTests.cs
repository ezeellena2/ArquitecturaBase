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
    public async Task Refreshing_everyones_permissions_reads_them_at_once_and_tells_only_whose_permissions_changed()
    {
        var harness = new HubHarness();
        var changed = Guid.CreateVersion7();
        var unchanged = Guid.CreateVersion7();
        harness.Permissions.Grants[changed] = ["control.read"];
        harness.Permissions.Grants[unchanged] = ["control.read"];

        await using var changedStream = harness.Hub.TryOpen(changed, new HashSet<string>(["control.read"]), null).Value;
        await using var unchangedStream = harness.Hub.TryOpen(unchanged, new HashSet<string>(["control.read"]), null).Value;
        await using var changedEnum = changedStream.Frames.GetAsyncEnumerator(Ct);
        await using var unchangedEnum = unchangedStream.Frames.GetAsyncEnumerator(Ct);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(changedEnum)).Kind);
        Assert.Equal(LiveNoticeFrameKind.Ready, (await NextAsync(unchangedEnum)).Kind);

        // M14: a role was edited. Every connected account is read again in one read, not one by one inside the
        // administrator's request, and only the account whose permissions changed hears it (and reads /api/me again).
        harness.Permissions.Grants[changed] = [];
        await harness.Hub.RefreshPermissionsAsync(allUsers: true, []);
        Assert.Equal((1, 0), (harness.Permissions.BatchReads, harness.Permissions.SingleReads));
        Assert.Equal(SystemLiveNotices.Permissions, (await NextAsync(changedEnum)).Notice!.Type);

        // The other account's next frame is the next notice it can see, not system.permissions.
        var entity = Guid.CreateVersion7();
        harness.Hub.Publish([LiveNotice.Permitted("control.thread", entity)]);
        var next = await NextAsync(unchangedEnum);
        Assert.Equal(("control.thread", entity), (next.Notice!.Type, next.Notice.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tab_away_while_its_permissions_change_reads_them_again_when_it_resumes(bool roleEdited)
    {
        var harness = new HubHarness();
        var away = Guid.CreateVersion7();
        var stayed = Guid.CreateVersion7();
        harness.Permissions.Grants[away] = ["control.read"];
        harness.Permissions.Grants[stayed] = ["control.read"];
        var permissions = new HashSet<string>(["control.read"]);

        // M14: one account's tab is reconnecting (its token expired) when its permissions change, because a role was edited
        // (everyone is read again) or because its own roles were. The other account's tab stays connected and keeps its own.
        LiveNoticeResumePoint awayPoint;
        await using (var awayStream = harness.Hub.TryOpen(away, permissions, null).Value)
        {
            await using var frames = awayStream.Frames.GetAsyncEnumerator(Ct);
            var ready = await NextAsync(frames);
            awayPoint = new LiveNoticeResumePoint(ready.Epoch!.Value, ready.EventId!.Value);
        }

        await using var stayedStream = harness.Hub.TryOpen(stayed, permissions, null).Value;
        await using var stayedFrames = stayedStream.Frames.GetAsyncEnumerator(Ct);
        var stayedReady = await NextAsync(stayedFrames);

        harness.Permissions.Grants[away] = [];
        await harness.Hub.RefreshPermissionsAsync(roleEdited, roleEdited ? [] : [away]);

        // The tab that was away hears it when it comes back, and reads /api/me again.
        await using var resumed = harness.Hub.TryOpen(away, new HashSet<string>(), null, awayPoint).Value;
        await using var resumedFrames = resumed.Frames.GetAsyncEnumerator(Ct);
        Assert.True((await NextAsync(resumedFrames)).Resumed);
        Assert.Equal(SystemLiveNotices.Permissions, (await NextAsync(resumedFrames)).Notice!.Type);

        // The account that stayed does not: neither while connected nor in another tab that resumes from before the change.
        var later = Guid.CreateVersion7();
        harness.Hub.Publish([LiveNotice.Permitted("control.thread", later)]);
        Assert.Equal(later, (await NextAsync(stayedFrames)).Notice!.Id);
        await using var otherTab = harness.Hub.TryOpen(
            stayed, permissions, null, new LiveNoticeResumePoint(stayedReady.Epoch!.Value, stayedReady.EventId!.Value)).Value;
        await using var otherFrames = otherTab.Frames.GetAsyncEnumerator(Ct);
        Assert.True((await NextAsync(otherFrames)).Resumed);
        Assert.Equal(later, (await NextAsync(otherFrames)).Notice!.Id);
    }

    [Fact]
    public async Task A_tab_that_reconnects_catches_up_on_what_it_missed_instead_of_reading_everything_again()
    {
        var harness = new HubHarness();
        var userId = Guid.CreateVersion7();
        var permissions = new HashSet<string>(["control.read"]);

        LiveNoticeFrame ready;
        long lastRead;
        await using (var first = harness.Hub.TryOpen(userId, permissions, null).Value)
        {
            await using var frames = first.Frames.GetAsyncEnumerator(Ct);
            ready = await NextAsync(frames);
            Assert.False(ready.Resumed);
            harness.Hub.Publish([LiveNotice.Permitted("control.thread", Guid.CreateVersion7())]);
            lastRead = (await NextAsync(frames)).EventId!.Value;
        }

        // M14: while the tab was away (its token expired), one notice it can see, one for someone else and one for it.
        var missed = Guid.CreateVersion7();
        var mine = Guid.CreateVersion7();
        harness.Hub.Publish([
            LiveNotice.Permitted("control.thread", missed),
            LiveNotice.ForUser("control.personal", Guid.CreateVersion7(), Guid.CreateVersion7()),
            LiveNotice.ForUser("control.personal", userId, mine),
        ]);

        await using var second = harness.Hub.TryOpen(userId, permissions, null, new LiveNoticeResumePoint(ready.Epoch!.Value, lastRead)).Value;
        await using var resumed = second.Frames.GetAsyncEnumerator(Ct);
        Assert.True((await NextAsync(resumed)).Resumed);
        Assert.Equal(missed, (await NextAsync(resumed)).Notice!.Id);
        Assert.Equal(mine, (await NextAsync(resumed)).Notice!.Id);

        // Nothing else was waiting: the next frame is the next notice.
        var later = Guid.CreateVersion7();
        harness.Hub.Publish([LiveNotice.Permitted("control.thread", later)]);
        Assert.Equal(later, (await NextAsync(resumed)).Notice!.Id);
    }

    [Fact]
    public async Task A_tab_from_another_process_or_older_than_what_the_hub_remembers_reads_everything_again()
    {
        var harness = new HubHarness(new LiveNoticesOptions { ReplayBufferSize = 2 });
        var userId = Guid.CreateVersion7();
        var permissions = new HashSet<string>(["control.read"]);
        Guid epoch;
        await using (var first = harness.Hub.TryOpen(userId, permissions, null).Value)
        {
            await using var frames = first.Frames.GetAsyncEnumerator(Ct);
            epoch = (await NextAsync(frames)).Epoch!.Value;
        }

        // Three notices while nobody was connected, and the hub remembers two: the first one is lost.
        harness.Hub.Publish([
            LiveNotice.Permitted("control.thread", Guid.CreateVersion7()),
            LiveNotice.Permitted("control.thread", Guid.CreateVersion7()),
            LiveNotice.Permitted("control.thread", Guid.CreateVersion7()),
        ]);

        foreach (var point in new[] { new LiveNoticeResumePoint(epoch, 0), new LiveNoticeResumePoint(Guid.CreateVersion7(), 3) })
        {
            await using var stream = harness.Hub.TryOpen(userId, permissions, null, point).Value;
            await using var frames = stream.Frames.GetAsyncEnumerator(Ct);
            var ready = await NextAsync(frames);
            Assert.False(ready.Resumed);
            // Where the tab starts over: it reads its screens again, as before M14.
            Assert.Equal(3, ready.EventId);
        }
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
        public int SingleReads { get; private set; }
        public int BatchReads { get; private set; }

        public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            SingleReads++;
            return Task.FromResult(Grants.TryGetValue(userId, out var set) ? set : (IReadOnlyCollection<string>)[]);
        }

        public Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>> GetPermissionsForUsersAsync(
            IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
        {
            BatchReads++;
            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>>(userIds.Distinct().ToDictionary(
                userId => userId, userId => Grants.TryGetValue(userId, out var set) ? set : (IReadOnlyCollection<string>)[]));
        }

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
