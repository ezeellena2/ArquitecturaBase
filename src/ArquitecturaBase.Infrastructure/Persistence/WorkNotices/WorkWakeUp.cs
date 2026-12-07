namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// El despertador de un worker (ADR 0038). Lo da <see cref="WorkWakeUps.Listen"/> por los trabajos que escucha, y la
/// conexión que escucha lo despierta con cada aviso de ellos. Un aviso que llega mientras el worker trabaja queda pendiente
/// y la próxima espera termina en el acto: así no se pierde el trabajo que se confirmó justo cuando terminaba de buscar.
/// Varios avisos pendientes cuentan como uno, y uno despierta a todas las esperas en curso.
/// </summary>
internal sealed class WorkWakeUp : IDisposable
{
    // Task.WaitAsync no acepta plazos de más de unos 49 días: una alarma lejana, como el aviso de un certificado, espera de a
    // tramos.
    private static readonly TimeSpan LongestTimer = TimeSpan.FromDays(30);

    private readonly Lock _lock = new();
    private readonly Action<WorkWakeUp>? _stopListening;
    private TaskCompletionSource _notice = NewNotice();
    private bool _pending;

    internal WorkWakeUp(Action<WorkWakeUp>? stopListening = null) => _stopListening = stopListening;

    public void Wake()
    {
        TaskCompletionSource notice;
        lock (_lock)
        {
            _pending = true;
            notice = _notice;
        }

        // Las continuaciones corren aparte: la conexión que escucha no se queda haciendo la vuelta del worker.
        notice.TrySetResult();
    }

    /// <summary>
    /// Hasta un aviso o hasta que pasa <paramref name="timeout"/>; sin plazo, sólo un aviso. Devuelve true si fue un aviso. El
    /// plazo queda registrado en el reloj antes de devolver la tarea.
    /// </summary>
    public async Task<bool> WaitAsync(TimeSpan? timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        Task notice;
        lock (_lock)
        {
            if (_pending)
            {
                _pending = false;
                return true;
            }

            if (_notice.Task.IsCompleted)
            {
                _notice = NewNotice();
            }

            notice = _notice.Task;
        }

        if (timeout is null)
        {
            await notice.WaitAsync(cancellationToken);
        }
        else if (!await NoticeWithinAsync(notice, timeout.Value, timeProvider, cancellationToken))
        {
            return false;
        }

        lock (_lock)
        {
            _pending = false;
        }

        return true;
    }

    /// <summary>Hasta un aviso o hasta la hora <paramref name="dueAtUtc"/>, contada desde ahora; sin hora, sólo un aviso.</summary>
    public Task<bool> WaitUntilAsync(DateTime? dueAtUtc, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return WaitAsync(dueAtUtc - timeProvider.GetUtcNow().UtcDateTime, timeProvider, cancellationToken);
    }

    /// <summary>Deja de escuchar: los avisos que lleguen después no lo despiertan.</summary>
    public void Dispose() => _stopListening?.Invoke(this);

    private static async Task<bool> NoticeWithinAsync(
        Task notice, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var endsAt = timeProvider.GetUtcNow() + timeout;
        for (var remaining = timeout; remaining > TimeSpan.Zero; remaining = endsAt - timeProvider.GetUtcNow())
        {
            try
            {
                await notice.WaitAsync(remaining < LongestTimer ? remaining : LongestTimer, timeProvider, cancellationToken);
                return true;
            }
            catch (TimeoutException)
            {
                // Terminó el tramo: el próximo, si queda plazo.
            }
        }

        return false;
    }

    private static TaskCompletionSource NewNotice() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
