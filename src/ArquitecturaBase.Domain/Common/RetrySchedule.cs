namespace ArquitecturaBase.Domain.Common;

/// <summary>
/// La escala única de reintentos (ADR 0038, regla común de errores). La espera arranca en la primera y se duplica en cada
/// falla hasta el tope. Cada trabajo fija la suya y, si los tiene, su límite de intentos y su vigencia: pasado cualquiera de
/// los dos no hay otro intento, y el trabajo queda fallido y a la vista. Lo que ya no sirve no sale tarde.
/// </summary>
public sealed record RetrySchedule
{
    public RetrySchedule(TimeSpan firstDelay, TimeSpan maxDelay, int? maxAttempts = null, TimeSpan? validity = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(firstDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDelay, firstDelay);
        if (maxAttempts is { } attempts)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1, nameof(maxAttempts));
        }

        if (validity is { } lifetime)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero, nameof(validity));
        }

        FirstDelay = firstDelay;
        MaxDelay = maxDelay;
        MaxAttempts = maxAttempts;
        Validity = validity;
    }

    public TimeSpan FirstDelay { get; }

    public TimeSpan MaxDelay { get; }

    /// <summary>Cuántos intentos hay en total, contando el primero; sin límite, null.</summary>
    public int? MaxAttempts { get; }

    /// <summary>Cuánto sirve el trabajo desde que se pidió; sin vigencia, null.</summary>
    public TimeSpan? Validity { get; }

    /// <summary>La espera después de la falla número <paramref name="failedAttempts"/>; la primera es la 1.</summary>
    public TimeSpan DelayAfter(int failedAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failedAttempts, 1);

        // Duplicar sin desbordar: cuando la espera pasaría el tope, es el tope.
        var factor = 1L << Math.Min(failedAttempts - 1, 62);
        return FirstDelay.Ticks > MaxDelay.Ticks / factor ? MaxDelay : TimeSpan.FromTicks(FirstDelay.Ticks * factor);
    }

    /// <summary>Si ya no sirve: pasó su vigencia desde que se pidió.</summary>
    public bool HasExpired(DateTime requestedAtUtc, DateTime nowUtc) =>
        Validity is { } validity && nowUtc - requestedAtUtc >= validity;

    /// <summary>
    /// La hora del próximo intento después de la falla número <paramref name="failedAttempts"/>, o null si no hay otro: se
    /// agotaron los intentos o caería después de la vigencia.
    /// </summary>
    public DateTime? NextAttemptAtUtc(int failedAttempts, DateTime requestedAtUtc, DateTime nowUtc)
    {
        if (failedAttempts >= MaxAttempts)
        {
            return null;
        }

        var nextAtUtc = nowUtc + DelayAfter(failedAttempts);
        return HasExpired(requestedAtUtc, nextAtUtc) ? null : nextAtUtc;
    }
}
