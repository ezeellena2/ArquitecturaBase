using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.LiveNotices;

/// <summary>
/// Outbox en memoria de avisos en vivo dentro de la unidad de trabajo (ADR 0043).
/// Todo lo publicado exige una unidad de trabajo activa (<see cref="Persistence.UnitOfWork"/>); <c>UnitOfWork</c> lo
/// descarta en <c>RollbackAsync</c> y lo libera recién después de <c>CommitAsync</c>.
/// </summary>
internal sealed partial class LiveNoticeOutbox(
    LiveNoticeHub hub,
    ILogger<LiveNoticeOutbox> logger) : ILiveNoticeOutbox
{
    private readonly List<LiveNotice> _notices = [];
    private readonly HashSet<NoticeKey> _seenNotices = [];
    private readonly HashSet<Guid> _permissionRefreshUsers = [];
    private readonly HashSet<Guid> _disconnectedUsers = [];
    private bool _refreshAllPermissions;
    private bool _inTransaction;

    internal bool IsInTransaction => _inTransaction;

    internal void EnterTransaction() => _inTransaction = true;

    internal void ExitTransaction() => _inTransaction = false;

    public void Publish(LiveNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        RequireActiveTransaction();

        var targetsKey = notice.TargetUserIds.Count == 0
            ? string.Empty
            : string.Join(',', notice.TargetUserIds.Order());
        var key = new NoticeKey(notice.Type, notice.Id, notice.AudienceKind, targetsKey);

        if (_seenNotices.Add(key))
        {
            _notices.Add(notice);
        }
    }

    public void NotifyPermissionsChanged(Guid? userId = null)
    {
        RequireActiveTransaction();

        if (userId is { } specificUserId)
        {
            _permissionRefreshUsers.Add(specificUserId);
        }
        else
        {
            _refreshAllPermissions = true;
        }
    }

    public void DisconnectUser(Guid userId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        RequireActiveTransaction();

        _disconnectedUsers.Add(userId);
    }

    internal async Task ReleaseAsync()
    {
        if (_notices.Count == 0 && !_refreshAllPermissions && _permissionRefreshUsers.Count == 0 && _disconnectedUsers.Count == 0)
        {
            return;
        }

        var notices = _notices.ToArray();
        var refreshAll = _refreshAllPermissions;
        var refreshUsers = _permissionRefreshUsers.ToArray();
        var disconnected = _disconnectedUsers.ToArray();
        Discard();

        try
        {
            if (disconnected.Length > 0)
            {
                hub.DisconnectUsers(disconnected);
            }

            if (refreshAll || refreshUsers.Length > 0)
            {
                await hub.RefreshPermissionsAsync(refreshAll, refreshUsers);
            }

            if (notices.Length > 0)
            {
                hub.Publish(notices);
            }
        }
        catch (Exception exception)
        {
            // El caso de uso ya confirmó en Postgres: una falla al empujar avisos efímeros nunca deshace ni rompe la respuesta.
            LogReleaseFailed(logger, exception.GetType().Name);
        }
    }

    internal void Discard()
    {
        _notices.Clear();
        _seenNotices.Clear();
        _permissionRefreshUsers.Clear();
        _disconnectedUsers.Clear();
        _refreshAllPermissions = false;
    }

    private void RequireActiveTransaction()
    {
        if (!_inTransaction)
        {
            throw new InvalidOperationException("Live notices must be published inside an active unit of work (ADR 0043).");
        }
    }

    private readonly record struct NoticeKey(string Type, Guid? Id, LiveNoticeAudienceKind AudienceKind, string Targets);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Releasing post-commit live notices failed with {ExceptionType}; clients recover on reconnect")]
    private static partial void LogReleaseFailed(ILogger logger, string exceptionType);
}
