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

    public Result<LiveNoticeStreamResponse> TryOpen(
        Guid userId,
        IReadOnlySet<string> effectivePermissions,
        DateTimeOffset? sessionExpiresAtUtc)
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

            if (!evictsOwnOldest && _totalConnections >= settings.MaxConnectionsTotal)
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

    internal void Publish(IReadOnlyList<LiveNotice> notices)
    {
        if (notices.Count == 0)
        {
            return;
        }

        List<(ConnectionSlot Slot, LiveNoticeResponse Response, long EventId)> deliveries = [];

        lock (_sync)
        {
            if (_totalConnections == 0)
            {
                return;
            }

            foreach (var notice in notices)
            {
                if (!catalog.Contains(notice.Type))
                {
                    continue;
                }

                var requiredPermissions = catalog.RequiredPermissions(notice.Type);
                var eventId = Interlocked.Increment(ref _nextEventId);
                var payload = new LiveNoticeResponse(notice.Type, notice.Id);

                foreach (var (connectedUserId, slots) in _connectionsByUser)
                {
                    var isExplicitTarget = notice.TargetUserIds.Contains(connectedUserId);

                    foreach (var slot in slots)
                    {
                        if (MatchesAudience(notice.AudienceKind, isExplicitTarget, requiredPermissions, slot.Permissions))
                        {
                            deliveries.Add((slot, payload, eventId));
                        }
                    }
                }
            }
        }

        foreach (var (slot, response, eventId) in deliveries)
        {
            if (slot.EnqueueNotice(response, eventId))
            {
                LogConnectionBufferOverflowed(logger, slot.UserId);
            }
        }
    }

    internal async Task RefreshPermissionsAsync(bool allUsers, IReadOnlyCollection<Guid> userIds)
    {
        Guid[] affectedUsers;
        lock (_sync)
        {
            if (_totalConnections == 0)
            {
                return;
            }

            affectedUsers = allUsers
                ? [.. _connectionsByUser.Keys]
                : [.. userIds.Where(_connectionsByUser.ContainsKey).Distinct()];
        }

        if (affectedUsers.Length == 0)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var permissionService = scope.ServiceProvider.GetRequiredService<IPermissionService>();
        var refreshed = new Dictionary<Guid, HashSet<string>>(affectedUsers.Length);

        foreach (var affectedUserId in affectedUsers)
        {
            var granted = await permissionService.GetPermissionsAsync(affectedUserId, CancellationToken.None);
            refreshed[affectedUserId] = new HashSet<string>(granted, StringComparer.Ordinal);
        }

        var systemPayload = new LiveNoticeResponse(SystemLiveNotices.Permissions, null);
        List<(ConnectionSlot Slot, long EventId)> targets = [];

        lock (_sync)
        {
            foreach (var (affectedUserId, freshSet) in refreshed)
            {
                if (!_connectionsByUser.TryGetValue(affectedUserId, out var slots))
                {
                    continue;
                }

                var eventId = Interlocked.Increment(ref _nextEventId);
                foreach (var slot in slots)
                {
                    slot.Permissions = freshSet;
                    targets.Add((slot, eventId));
                }
            }
        }

        foreach (var (slot, eventId) in targets)
        {
            if (slot.EnqueueNotice(systemPayload, eventId))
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
            ReconnectionInterval: TimeSpan.FromMilliseconds(settings.ReconnectRetryMilliseconds));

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
