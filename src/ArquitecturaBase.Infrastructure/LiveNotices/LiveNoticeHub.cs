using System.Runtime.CompilerServices;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Notifications;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.LiveNotices;

/// <summary>
/// Despachador en memoria de avisos en vivo para una instalación single-replica (ADR 0043).
/// Mantiene hasta <see cref="LiveNoticesOptions.MaxConnectionsPerUser"/> streams por cuenta (desplazando al más viejo con
/// <c>replaced</c>), un tope global <see cref="LiveNoticesOptions.MaxConnectionsTotal"/>, colas acotadas que colapsan en
/// <c>resync</c> sin bloquear a quien publica y recarga de permisos o desconexión en caliente.
/// </summary>
internal sealed partial class LiveNoticeHub(
    ILiveNoticeCatalog catalog,
    IOptions<LiveNoticesOptions> options,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<LiveNoticeHub> logger) : ILiveNoticeHub
{
    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, List<ConnectionSlot>> _connectionsByUser = [];
    private int _totalConnections;
    private long _nextEventId;

    // M14: a tab that reconnects (every 15 minutes, when its token expires) catches up on what it missed instead of reading
    // every screen again. The epoch tells ids of this process from those of a previous one.
    private readonly Guid _epoch = Guid.CreateVersion7();
    private readonly Queue<BufferedNotice> _recent = new();

    public int TotalConnections
    {
        get
        {
            lock (_sync)
            {
                return _totalConnections;
            }
        }
    }

    public Result CheckCapacity(Guid userId)
    {
        var settings = options.Value;
        lock (_sync)
        {
            _connectionsByUser.TryGetValue(userId, out var userSlots);
            if (HasRoomFor(userSlots, settings))
            {
                return Result.Success();
            }

            LogConnectionRejectedTotalLimit(logger, userId, _totalConnections);
        }

        return LiveNoticeErrors.TooManyConnections(settings.LimitExceededRetryAfterSeconds);
    }

    public Result<LiveNoticeStreamResponse> TryOpen(
        Guid userId,
        IReadOnlySet<string> effectivePermissions,
        DateTimeOffset? sessionExpiresAtUtc,
        LiveNoticeResumePoint? resumeFrom = null)
    {
        ArgumentNullException.ThrowIfNull(effectivePermissions);

        var settings = options.Value;
        ConnectionSlot? evicted = null;
        ConnectionSlot slot;
        int userCount;
        int totalCount;

        lock (_sync)
        {
            _connectionsByUser.TryGetValue(userId, out var userSlots);
            var evictsOwnOldest = userSlots is not null && userSlots.Count >= settings.MaxConnectionsPerUser;

            if (!HasRoomFor(userSlots, settings))
            {
                LogConnectionRejectedTotalLimit(logger, userId, _totalConnections);
                return LiveNoticeErrors.TooManyConnections(settings.LimitExceededRetryAfterSeconds);
            }

            if (evictsOwnOldest && userSlots is not null)
            {
                evicted = userSlots[0];
                userSlots.RemoveAt(0);
                evicted.DetachedFromHub = true;
                _totalConnections--;
            }

            userSlots ??= [];
            if (userSlots.Count == 0)
            {
                _connectionsByUser[userId] = userSlots;
            }

            slot = new ConnectionSlot(
                userId,
                new HashSet<string>(effectivePermissions, StringComparer.Ordinal),
                sessionExpiresAtUtc,
                settings.ChannelCapacity);
            userSlots.Add(slot);
            _totalConnections++;
            userCount = userSlots.Count;
            totalCount = _totalConnections;
            Resume(slot, resumeFrom);
        }

        if (evicted is not null)
        {
            evicted.Replace();
            LogConnectionEvictedOldest(logger, userId, userCount);
        }

        LogConnectionOpened(logger, userId, userCount, totalCount);

        var lease = new ConnectionLease(this, slot);
        return new LiveNoticeStreamResponse(ReadFramesAsync(slot, settings), lease);
    }

    // An account at its own limit displaces its oldest stream; any other new stream needs room under the total limit.
    private bool HasRoomFor(List<ConnectionSlot>? userSlots, LiveNoticesOptions settings) =>
        (userSlots is not null && userSlots.Count >= settings.MaxConnectionsPerUser) || _totalConnections < settings.MaxConnectionsTotal;

    // Al reanudar la escucha de PostgreSQL, las pestañas con operaciones abiertas vuelven a leer su estado.
    internal void ResyncConnected(string type)
    {
        Guid[] users;
        lock (_sync) users = [.. _connectionsByUser.Keys];
        if (users.Length > 0) Publish([LiveNotice.ForUsers(type, users)]);
    }

    internal void Publish(IReadOnlyList<LiveNotice> notices)
    {
        if (notices.Count == 0)
        {
            return;
        }

        List<ConnectionSlot> overflowed = [];

        // M14: enqueued under the lock, so every stream gets its notices in the order of their ids and the last id a tab read
        // is where it resumes. Enqueuing never blocks.
        lock (_sync)
        {
            foreach (var notice in notices)
            {
                if (!catalog.Contains(notice.Type))
                {
                    continue;
                }

                var requiredPermissions = catalog.RequiredPermissions(notice.Type);
                var eventId = Interlocked.Increment(ref _nextEventId);
                var payload = new LiveNoticeResponse(notice.Type, notice.Id);
                // Also while nobody is connected: a tab that comes back after a gap catches up on it too.
                Remember(new BufferedNotice(eventId, payload, notice.AudienceKind, notice.TargetUserIds, requiredPermissions));

                foreach (var (connectedUserId, slots) in _connectionsByUser)
                {
                    var isExplicitTarget = notice.TargetUserIds.Contains(connectedUserId);

                    foreach (var slot in slots)
                    {
                        if (MatchesAudience(notice.AudienceKind, isExplicitTarget, requiredPermissions, slot.Permissions)
                            && slot.EnqueueNotice(payload, eventId))
                        {
                            overflowed.Add(slot);
                        }
                    }
                }
            }
        }

        foreach (var slot in overflowed)
        {
            LogConnectionBufferOverflowed(logger, slot.UserId);
        }
    }

    internal async Task RefreshPermissionsAsync(bool allUsers, IReadOnlyCollection<Guid> userIds)
    {
        Guid[] connectedUsers;
        lock (_sync)
        {
            connectedUsers = allUsers
                ? [.. _connectionsByUser.Keys]
                : [.. userIds.Where(_connectionsByUser.ContainsKey).Distinct()];
        }

        // M14: one read for every connected account, inside the administrator's request, instead of one per account.
        IReadOnlyDictionary<Guid, IReadOnlyCollection<string>> granted = new Dictionary<Guid, IReadOnlyCollection<string>>();
        if (connectedUsers.Length > 0)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var permissionService = scope.ServiceProvider.GetRequiredService<IPermissionService>();
            granted = await permissionService.GetPermissionsForUsersAsync(connectedUsers, CancellationToken.None);
        }

        var systemPayload = new LiveNoticeResponse(SystemLiveNotices.Permissions, null);
        List<ConnectionSlot> overflowed = [];

        lock (_sync)
        {
            HashSet<Guid> compared = [];
            foreach (var (affectedUserId, permissions) in granted)
            {
                if (!_connectionsByUser.TryGetValue(affectedUserId, out var slots))
                {
                    continue;
                }

                compared.Add(affectedUserId);

                // Only an account whose permissions changed hears it, and reads /api/me again: the others keep their screens.
                var freshSet = new HashSet<string>(permissions, StringComparer.Ordinal);
                if (slots.All(slot => slot.Permissions.SetEquals(freshSet)))
                {
                    continue;
                }

                var eventId = Interlocked.Increment(ref _nextEventId);
                Remember(new BufferedNotice(eventId, systemPayload, LiveNoticeAudienceKind.OnlyUsers, [affectedUserId], []));
                foreach (var slot in slots)
                {
                    slot.Permissions = freshSet;
                    if (slot.EnqueueNotice(systemPayload, eventId))
                    {
                        overflowed.Add(slot);
                    }
                }
            }

            RememberForTabsAway(allUsers, userIds, compared, systemPayload);
        }

        foreach (var slot in overflowed)
        {
            LogConnectionBufferOverflowed(logger, slot.UserId);
        }
    }

    // Under _sync. A tab away at this moment (reconnecting after its token expired) could not be compared: whoever the change
    // may reach and had no stream to compare hears system.permissions when a tab resumes, and reads /api/me again. It is only
    // remembered, so no connected stream receives it.
    private void RememberForTabsAway(bool allUsers, IReadOnlyCollection<Guid> userIds, HashSet<Guid> compared, LiveNoticeResponse payload)
    {
        if (allUsers)
        {
            Remember(new BufferedNotice(
                Interlocked.Increment(ref _nextEventId), payload, LiveNoticeAudienceKind.OnlyUsers, compared, [], ExceptTargets: true));
            return;
        }

        Guid[] away = [.. userIds.Where(userId => !compared.Contains(userId)).Distinct()];
        if (away.Length > 0)
        {
            Remember(new BufferedNotice(Interlocked.Increment(ref _nextEventId), payload, LiveNoticeAudienceKind.OnlyUsers, away, []));
        }
    }

    // Under _sync.
    private void Remember(BufferedNotice notice)
    {
        _recent.Enqueue(notice);
        while (_recent.Count > options.Value.ReplayBufferSize)
        {
            _recent.Dequeue();
        }
    }

    // Under _sync, right after the slot joined: what it missed goes first, before anything published later. It resumes when
    // the tab comes from this process and every id after the last one it read is still remembered; otherwise its ready says
    // it did not, and the tab reads its screens again as before.
    private void Resume(ConnectionSlot slot, LiveNoticeResumePoint? resumeFrom)
    {
        slot.LastEventIdAtOpen = _nextEventId;
        if (resumeFrom is not { } point || point.Epoch != _epoch || point.LastEventId > _nextEventId
            || (point.LastEventId < _nextEventId && (_recent.Count == 0 || _recent.Peek().EventId > point.LastEventId + 1)))
        {
            return;
        }

        slot.Resumed = true;
        foreach (var missed in _recent)
        {
            if (missed.EventId > point.LastEventId
                && missed.Reaches(slot.UserId, slot.Permissions)
                && slot.EnqueueNotice(missed.Payload, missed.EventId))
            {
                LogConnectionBufferOverflowed(logger, slot.UserId);
            }
        }
    }

    internal void DisconnectUsers(IReadOnlyCollection<Guid> userIds)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        List<ConnectionSlot> closed = [];

        lock (_sync)
        {
            foreach (var userId in userIds.Distinct())
            {
                if (!_connectionsByUser.Remove(userId, out var slots))
                {
                    continue;
                }

                foreach (var slot in slots)
                {
                    slot.DetachedFromHub = true;
                    _totalConnections--;
                    closed.Add(slot);
                }
            }
        }

        foreach (var slot in closed)
        {
            slot.Close("session-revoked");
        }
    }

    private void ReleaseSlot(ConnectionSlot slot)
    {
        int totalAfter;
        var detachedNow = false;

        lock (_sync)
        {
            if (!slot.DetachedFromHub)
            {
                slot.DetachedFromHub = true;
                detachedNow = true;
                _totalConnections--;

                if (_connectionsByUser.TryGetValue(slot.UserId, out var slots))
                {
                    slots.Remove(slot);
                    if (slots.Count == 0)
                    {
                        _connectionsByUser.Remove(slot.UserId);
                    }
                }
            }

            totalAfter = _totalConnections;
        }

        var reason = slot.Close("disposed");
        if (detachedNow || reason is "replaced" or "session-revoked" or "token-expired")
        {
            LogConnectionClosed(logger, slot.UserId, reason, totalAfter);
        }
    }

    private async IAsyncEnumerable<LiveNoticeFrame> ReadFramesAsync(
        ConnectionSlot slot,
        LiveNoticesOptions settings,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new LiveNoticeFrame(
            LiveNoticeFrameKind.Ready,
            EventId: slot.LastEventIdAtOpen,
            ReconnectionInterval: TimeSpan.FromMilliseconds(settings.ReconnectRetryMilliseconds),
            Epoch: _epoch,
            Resumed: slot.Resumed);

        var heartbeat = TimeSpan.FromSeconds(settings.HeartbeatSeconds);

        while (!cancellationToken.IsCancellationRequested)
        {
            while (slot.TryDequeue(out var frame))
            {
                yield return frame;
            }

            if (slot.TryTakeTerminalFrame(out var terminal, out var isClosed))
            {
                if (terminal is not null)
                {
                    yield return terminal;
                }

                yield break;
            }

            if (isClosed)
            {
                yield break;
            }

            var waitDuration = heartbeat;
            if (slot.SessionExpiresAtUtc is { } expiresAtUtc)
            {
                var remaining = expiresAtUtc - timeProvider.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    slot.Close("token-expired");
                    yield break;
                }

                if (remaining < waitDuration)
                {
                    waitDuration = remaining;
                }
            }

            var wakeTask = slot.WaitForSignalAsync();
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delayTask = Task.Delay(waitDuration, timeProvider, delayCts.Token);

            var completed = await Task.WhenAny(wakeTask, delayTask);
            if (completed == wakeTask)
            {
                await delayCts.CancelAsync();
                continue;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (slot.SessionExpiresAtUtc is { } exp && timeProvider.GetUtcNow() >= exp)
            {
                slot.Close("token-expired");
                yield break;
            }

            yield return new LiveNoticeFrame(LiveNoticeFrameKind.Ping);
        }
    }

    private static bool MatchesAudience(
        LiveNoticeAudienceKind audienceKind,
        bool isExplicitTarget,
        IReadOnlyCollection<string> requiredPermissions,
        HashSet<string> userPermissions) => audienceKind switch
    {
        LiveNoticeAudienceKind.OnlyUsers => isExplicitTarget,
        LiveNoticeAudienceKind.UsersOrPermitted => isExplicitTarget || HasAnyPermission(requiredPermissions, userPermissions),
        _ => HasAnyPermission(requiredPermissions, userPermissions),
    };

    private static bool HasAnyPermission(IReadOnlyCollection<string> requiredPermissions, HashSet<string> userPermissions) =>
        requiredPermissions.Count > 0 && requiredPermissions.Any(userPermissions.Contains);

    // ExceptTargets: everyone but the targets, for the accounts a permission refresh could not compare (M14).
    private sealed record BufferedNotice(
        long EventId,
        LiveNoticeResponse Payload,
        LiveNoticeAudienceKind Audience,
        IReadOnlyCollection<Guid> Targets,
        IReadOnlyCollection<string> RequiredPermissions,
        bool ExceptTargets = false)
    {
        public bool Reaches(Guid userId, HashSet<string> permissions) => ExceptTargets
            ? !Targets.Contains(userId)
            : MatchesAudience(Audience, Targets.Contains(userId), RequiredPermissions, permissions);
    }

    private sealed class ConnectionLease(LiveNoticeHub hub, ConnectionSlot slot) : IAsyncDisposable
    {
        private int _disposed;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                hub.ReleaseSlot(slot);
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class ConnectionSlot(
        Guid userId,
        HashSet<string> initialPermissions,
        DateTimeOffset? sessionExpiresAtUtc,
        int capacity)
    {
        private readonly Lock _queueLock = new();
        private readonly Queue<LiveNoticeFrame> _queue = new();
        private TaskCompletionSource<bool> _signal = NewSignal();
        private bool _resyncQueued;
        private bool _closed;
        private string _closeReason = "client-disconnect";
        private LiveNoticeFrame? _terminalFrame;
        private HashSet<string> _permissions = initialPermissions;

        public Guid UserId { get; } = userId;

        public DateTimeOffset? SessionExpiresAtUtc { get; } = sessionExpiresAtUtc;

        public bool DetachedFromHub { get; set; }

        /// <summary>M14: whether this stream caught up on what its tab missed, and the last id published when it opened.</summary>
        public bool Resumed { get; set; }

        public long LastEventIdAtOpen { get; set; }

        public HashSet<string> Permissions
        {
            get => Volatile.Read(ref _permissions);
            set => Volatile.Write(ref _permissions, value);
        }

        /// <returns><c>true</c> si la cola desbordó y se colapsó en <c>resync</c>.</returns>
        public bool EnqueueNotice(LiveNoticeResponse notice, long eventId)
        {
            var overflowed = false;
            TaskCompletionSource<bool> signalToSet;

            lock (_queueLock)
            {
                if (_closed || _resyncQueued)
                {
                    return false;
                }

                if (_queue.Count >= capacity)
                {
                    _queue.Clear();
                    _resyncQueued = true;
                    _queue.Enqueue(new LiveNoticeFrame(LiveNoticeFrameKind.Resync));
                    overflowed = true;
                }
                else
                {
                    _queue.Enqueue(new LiveNoticeFrame(LiveNoticeFrameKind.Notice, notice, eventId));
                }

                signalToSet = _signal;
            }

            signalToSet.TrySetResult(true);
            return overflowed;
        }

        public void Replace()
        {
            TaskCompletionSource<bool> signalToSet;
            lock (_queueLock)
            {
                if (_closed)
                {
                    return;
                }

                _closed = true;
                _closeReason = "replaced";
                _queue.Clear();
                _resyncQueued = false;
                _terminalFrame = new LiveNoticeFrame(LiveNoticeFrameKind.Replaced);
                signalToSet = _signal;
            }

            signalToSet.TrySetResult(true);
        }

        public string Close(string reason)
        {
            TaskCompletionSource<bool> signalToSet;
            string effectiveReason;

            lock (_queueLock)
            {
                if (!_closed)
                {
                    _closed = true;
                    _closeReason = reason;
                }

                effectiveReason = _closeReason;
                signalToSet = _signal;
            }

            signalToSet.TrySetResult(true);
            return effectiveReason;
        }

        public bool TryDequeue(out LiveNoticeFrame frame)
        {
            lock (_queueLock)
            {
                if (_queue.TryDequeue(out var next))
                {
                    if (next.Kind == LiveNoticeFrameKind.Resync)
                    {
                        _resyncQueued = false;
                    }

                    frame = next;
                    return true;
                }

                frame = null!;
                return false;
            }
        }

        public bool TryTakeTerminalFrame(out LiveNoticeFrame? terminalFrame, out bool isClosed)
        {
            lock (_queueLock)
            {
                isClosed = _closed;
                terminalFrame = _terminalFrame;
                _terminalFrame = null;
                return terminalFrame is not null;
            }
        }

        public Task WaitForSignalAsync()
        {
            lock (_queueLock)
            {
                if (_closed || _queue.Count > 0 || _terminalFrame is not null)
                {
                    return Task.CompletedTask;
                }

                if (_signal.Task.IsCompleted)
                {
                    _signal = NewSignal();
                }

                return _signal.Task;
            }
        }

        private static TaskCompletionSource<bool> NewSignal() =>
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Live notices stream opened for user {UserId} ({UserConnections} user connections, {TotalConnections} total)")]
    private static partial void LogConnectionOpened(ILogger logger, Guid userId, int userConnections, int totalConnections);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Live notices stream closed for user {UserId} with reason {Reason} ({TotalConnections} total)")]
    private static partial void LogConnectionClosed(ILogger logger, Guid userId, string reason, int totalConnections);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Evicted oldest live notices stream for user {UserId} after reaching {UserConnections} connections")]
    private static partial void LogConnectionEvictedOldest(ILogger logger, Guid userId, int userConnections);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Rejected live notices stream for user {UserId} because installation reached {TotalConnections} active streams")]
    private static partial void LogConnectionRejectedTotalLimit(ILogger logger, Guid userId, int totalConnections);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Live notices buffer overflowed for user {UserId}; collapsed pending items into resync")]
    private static partial void LogConnectionBufferOverflowed(ILogger logger, Guid userId);
}
