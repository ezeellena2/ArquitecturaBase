namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// Los despertadores de los workers de esta copia de la app, por trabajo (ADR 0038). <see cref="WorkNoticeListener"/>
/// despierta a los de cada aviso, y a todos cada vez que empieza a escuchar, porque mientras no escuchaba se pudo perder un
/// aviso.
/// </summary>
internal sealed class WorkWakeUps
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<WorkWakeUp>> _byWork = new(StringComparer.Ordinal);

    /// <summary>Un despertador para <paramref name="works"/>; deja de escuchar cuando se descarta.</summary>
    public WorkWakeUp Listen(IReadOnlyCollection<string> works)
    {
        ArgumentNullException.ThrowIfNull(works);
        if (works.Count == 0 || works.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A worker listens to one named work at least.", nameof(works));
        }

        var wakeUp = new WorkWakeUp(StopListening);
        lock (_lock)
        {
            foreach (var work in works.Distinct(StringComparer.Ordinal))
            {
                if (!_byWork.TryGetValue(work, out var listeners))
                {
                    _byWork[work] = listeners = [];
                }

                listeners.Add(wakeUp);
            }
        }

        return wakeUp;
    }

    /// <summary>Despierta a los que escuchan <paramref name="work"/>.</summary>
    public void Wake(string work)
    {
        ArgumentNullException.ThrowIfNull(work);

        WorkWakeUp[] woken;
        lock (_lock)
        {
            woken = _byWork.TryGetValue(work, out var listeners) ? [.. listeners] : [];
        }

        foreach (var wakeUp in woken)
        {
            wakeUp.Wake();
        }
    }

    /// <summary>Despierta a todos: revisan una vez lo que se pudo guardar mientras nadie escuchaba.</summary>
    public void WakeAll()
    {
        WorkWakeUp[] woken;
        lock (_lock)
        {
            woken = [.. _byWork.Values.SelectMany(listeners => listeners).Distinct()];
        }

        foreach (var wakeUp in woken)
        {
            wakeUp.Wake();
        }
    }

    private void StopListening(WorkWakeUp wakeUp)
    {
        lock (_lock)
        {
            foreach (var (work, listeners) in _byWork.ToArray())
            {
                if (listeners.Remove(wakeUp) && listeners.Count == 0)
                {
                    _byWork.Remove(work);
                }
            }
        }
    }
}
