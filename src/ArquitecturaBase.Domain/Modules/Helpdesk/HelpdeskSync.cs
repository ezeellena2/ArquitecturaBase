using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>
/// La consulta a Jira de la instalación (ADR 0036, enmienda): una sola fila, que se toma al empezar y al guardar una
/// consulta, así no se llama a Jira más de una vez por <see cref="MinimumInterval"/> aunque haya varios hosts. Guarda cuándo
/// empezó la última (<see cref="QueriedAtUtc"/>), desde cuándo mirar la próxima (<see cref="CheckedUpToUtc"/>, el comienzo
/// de la última que se guardó) y si la última falló. La migración siembra la fila.
/// </summary>
public sealed class HelpdeskSync : Entity
{
    /// <summary>El id de la única fila.</summary>
    public static readonly Guid SingletonId = new("0193a0c0-0000-7000-8000-000000000001");

    /// <summary>Como mucho una consulta a Jira en este tiempo: quien entra antes usa lo guardado.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(1);

    /// <summary>Lo que se mira para atrás de la consulta anterior, porque la búsqueda de Jira tarda en ver lo recién cambiado.</summary>
    public static readonly TimeSpan SearchMargin = TimeSpan.FromMinutes(5);

    /// <summary>La reserva durable se puede reemplazar si no se libera.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// La consulta programada (cada dos minutos) mira sólo los pedidos abiertos con actividad en este tiempo: su alta o un
    /// cambio guardado, también el que trae la consulta (M1).
    /// </summary>
    public static readonly TimeSpan ActivityWindow = TimeSpan.FromDays(1);

    /// <summary>Sin actividad reciente, los pedidos abiertos se consultan una vez en este tiempo desde la última consulta.</summary>
    public static readonly TimeSpan IdleQueryInterval = TimeSpan.FromHours(1);

    private HelpdeskSync()
        : base(SingletonId)
    {
    }

    public DateTime? QueriedAtUtc { get; private set; }
    public DateTime? CheckedUpToUtc { get; private set; }
    public bool LastQueryFailed { get; private set; }

    public Guid? PendingRequestId { get; private set; }
    public DateTime? RequestedAtUtc { get; private set; }
    public long SyncRevision { get; private set; }

    public bool IsPending(DateTime nowUtc) =>
        PendingRequestId is not null && IsWithinPendingLifetime(RequestedAtUtc, nowUtc);

    public static bool IsWithinPendingLifetime(DateTime? requestedAtUtc, DateTime nowUtc) =>
        requestedAtUtc is { } requested && nowUtc < requested + PendingLifetime;

    public bool TryRequest(Guid messageId, DateTime nowUtc, bool targetDue)
    {
        if (IsPending(nowUtc) || (!targetDue && !IsDue(nowUtc))) return false;

        PendingRequestId = messageId;
        RequestedAtUtc = nowUtc;
        return true;
    }

    public bool FinishRequest(Guid messageId, bool failed)
    {
        if (PendingRequestId != messageId) return false;

        PendingRequestId = null;
        RequestedAtUtc = null;
        LastQueryFailed = failed;
        return true;
    }

    public void RecordChanges() => SyncRevision++;

    private bool IsDue(DateTime nowUtc) => QueriedAtUtc is not { } last || last + MinimumInterval <= nowUtc;

    /// <summary>
    /// Desde cuándo cuenta la actividad de un pedido abierto para la consulta programada: <see cref="ActivityWindow"/> para atrás,
    /// o null (cualquier pedido abierto) si no hubo consulta o pasó <see cref="IdleQueryInterval"/> desde la última.
    /// </summary>
    public static DateTime? ScheduledActivitySince(DateTime? queriedAtUtc, DateTime nowUtc) =>
        queriedAtUtc is { } last && nowUtc < last + IdleQueryInterval ? nowUtc - ActivityWindow : null;

    /// <summary>La fila antes de la primera consulta.</summary>
    public static HelpdeskSync Create() => new();

    /// <summary>
    /// Empieza una consulta si pasó <see cref="MinimumInterval"/> desde la anterior, y devuelve cuántos minutos mirar para
    /// atrás: desde el comienzo de la última que se guardó, con <see cref="SearchMargin"/> (null la primera vez: todos los
    /// tickets). Si no pasó, no cambia nada y devuelve <see cref="HelpdeskSyncErrors.NotDue"/>.
    /// </summary>
    public Result<int?> Start(DateTime nowUtc)
    {
        if (!IsDue(nowUtc)) return HelpdeskSyncErrors.NotDue;

        QueriedAtUtc = nowUtc;
        if (CheckedUpToUtc is not { } since) return Result.Success<int?>(null);

        var minutes = Math.Ceiling((nowUtc - since + SearchMargin).TotalMinutes);
        return Result.Success<int?>((int)Math.Max(minutes, SearchMargin.TotalMinutes));
    }

    /// <summary>
    /// Respondió la consulta que empezó a <paramref name="startedAtUtc"/>: la próxima mira desde ahí. Devuelve false si ya
    /// se guardó una que empezó después; entonces lo que trajo ésta es más viejo y no se guarda.
    /// </summary>
    public bool Complete(DateTime startedAtUtc)
    {
        if (CheckedUpToUtc >= startedAtUtc) return false;

        CheckedUpToUtc = startedAtUtc;
        if (QueriedAtUtc == startedAtUtc) LastQueryFailed = false;
        return true;
    }

    /// <summary>Falló la consulta que empezó a <paramref name="startedAtUtc"/>; cuenta sólo si es la última que empezó.</summary>
    public void Fail(DateTime startedAtUtc)
    {
        if (QueriedAtUtc == startedAtUtc) LastQueryFailed = true;
    }
}
