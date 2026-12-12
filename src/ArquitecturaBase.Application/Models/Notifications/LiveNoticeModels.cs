namespace ArquitecturaBase.Application.Models.Notifications;

/// <summary>Avisos reservados del núcleo (ADR 0043).</summary>
public static class SystemLiveNotices
{
    public const string Permissions = "system.permissions";
}

public enum LiveNoticeAudienceKind
{
    Permitted,
    OnlyUsers,
    UsersOrPermitted,
}

/// <summary>
/// Aviso liviano publicado dentro de una unidad de trabajo y liberado recién después de confirmar (ADR 0043).
/// Transporta únicamente el tipo y un identificador opcional; nunca datos de negocio ni personales.
/// </summary>
public sealed record LiveNotice
{
    private LiveNotice(string type, Guid? id, LiveNoticeAudienceKind audienceKind, IReadOnlyCollection<Guid> targetUserIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(targetUserIds);

        Type = type;
        Id = id;
        AudienceKind = audienceKind;
        TargetUserIds = targetUserIds;
    }

    public string Type { get; }

    public Guid? Id { get; }

    public LiveNoticeAudienceKind AudienceKind { get; }

    public IReadOnlyCollection<Guid> TargetUserIds { get; }

    public static LiveNotice Permitted(string type, Guid? id = null) =>
        new(type, id, LiveNoticeAudienceKind.Permitted, []);

    public static LiveNotice ForUser(string type, Guid userId, Guid? id = null) =>
        ForUsers(type, [userId], id);

    public static LiveNotice ForUsers(string type, IReadOnlyCollection<Guid> userIds, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var distinct = userIds.Where(candidate => candidate != Guid.Empty).Distinct().ToArray();
        if (distinct.Length == 0)
        {
            throw new ArgumentException("At least one target user is required.", nameof(userIds));
        }

        return new LiveNotice(type, id, LiveNoticeAudienceKind.OnlyUsers, distinct);
    }

    public static LiveNotice ForUserOrPermitted(string type, Guid userId, Guid? id = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(userId, Guid.Empty);
        return new LiveNotice(type, id, LiveNoticeAudienceKind.UsersOrPermitted, [userId]);
    }
}

/// <summary>Carga JSON de un evento <c>notice</c> en <c>GET /api/live-notices</c>.</summary>
public sealed record LiveNoticeResponse(string Type, Guid? Id);

public enum LiveNoticeFrameKind
{
    Ready,
    Notice,
    Ping,
    Resync,
    Replaced,
}

/// <summary>Cuadro interno del stream SSE antes de formatearse en el borde HTTP.</summary>
public sealed record LiveNoticeFrame(
    LiveNoticeFrameKind Kind,
    LiveNoticeResponse? Notice = null,
    long? EventId = null,
    TimeSpan? ReconnectionInterval = null,
    Guid? Epoch = null,
    bool Resumed = false);

/// <summary>
/// Desde dónde reanuda una pestaña que se reconecta (M14): la época del hub que la atendía y el último aviso que leyó, como lo
/// manda en <c>Last-Event-ID</c> (<c>&lt;época&gt;.&lt;id&gt;</c>). Lo que no se lee así es una pestaña que empieza de cero.
/// </summary>
public sealed record LiveNoticeResumePoint(Guid Epoch, long LastEventId)
{
    public static LiveNoticeResumePoint? Parse(string? value)
    {
        var separator = string.IsNullOrWhiteSpace(value) ? -1 : value.IndexOf('.', StringComparison.Ordinal);
        return separator > 0
            && Guid.TryParseExact(value![..separator], "N", out var epoch)
            && long.TryParse(value[(separator + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var lastEventId)
            ? new LiveNoticeResumePoint(epoch, lastEventId)
            : null;
    }
}

/// <summary>Suscripción abierta sobre <c>ILiveNoticeHub</c>; al descartarse libera el cupo de conexión.</summary>
public sealed class LiveNoticeStreamResponse(
    IAsyncEnumerable<LiveNoticeFrame> frames,
    IAsyncDisposable lease) : IAsyncDisposable
{
    public IAsyncEnumerable<LiveNoticeFrame> Frames { get; } = frames ?? throw new ArgumentNullException(nameof(frames));

    public ValueTask DisposeAsync() => lease.DisposeAsync();
}
