namespace ArquitecturaBase.Application.Services.Delivery;

/// <summary>Null ends the round. Zero wakes the consumer immediately after any short in-memory wait.</summary>
internal static class DeliveryRoundTiming
{
    internal static (TimeSpan WaitInMemory, TimeSpan? NextRound) Calculate(
        DateTime? nextDueUtc, TimeSpan shortWait, TimeProvider timeProvider)
    {
        if (nextDueUtc is not { } due) return (TimeSpan.Zero, null);

        var wait = due - timeProvider.GetUtcNow().UtcDateTime;
        if (wait > shortWait) return (TimeSpan.Zero, wait);
        return (wait > TimeSpan.Zero ? wait : TimeSpan.Zero, TimeSpan.Zero);
    }
}
