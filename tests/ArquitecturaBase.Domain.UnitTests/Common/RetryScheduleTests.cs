using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.UnitTests.Common;

/// <summary>
/// ADR 0038, la regla común de errores: una sola escala que arranca en la primera espera y se duplica hasta el tope. Cada
/// trabajo fija su límite de intentos y su vigencia; pasado cualquiera de los dos no hay otro intento.
/// </summary>
public sealed class RetryScheduleTests
{
    private static readonly DateTime RequestedAtUtc = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_wait_doubles_from_the_first_delay_up_to_the_cap()
    {
        var schedule = new RetrySchedule(TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));

        Assert.Equal(
            [30, 60, 120, 240, 300, 300],
            Enumerable.Range(1, 6).Select(failures => schedule.DelayAfter(failures).TotalSeconds));
    }

    [Fact]
    public void Many_failures_stay_at_the_cap()
    {
        var schedule = new RetrySchedule(TimeSpan.FromSeconds(1), TimeSpan.FromHours(1));

        Assert.Equal(TimeSpan.FromHours(1), schedule.DelayAfter(64));
        Assert.Equal(TimeSpan.FromHours(1), schedule.DelayAfter(int.MaxValue));
    }

    [Fact]
    public void Without_limits_there_is_always_a_next_attempt()
    {
        var schedule = new RetrySchedule(TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));
        var nowUtc = RequestedAtUtc.AddDays(30);

        Assert.Equal(nowUtc.AddHours(1), schedule.NextAttemptAtUtc(100, RequestedAtUtc, nowUtc));
        Assert.False(schedule.HasExpired(RequestedAtUtc, nowUtc));
    }

    [Fact]
    public void The_attempt_limit_ends_the_retries()
    {
        var schedule = new RetrySchedule(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), maxAttempts: 3);
        var nowUtc = RequestedAtUtc.AddMinutes(1);

        Assert.Equal(nowUtc.AddSeconds(30), schedule.NextAttemptAtUtc(2, RequestedAtUtc, nowUtc));
        Assert.Null(schedule.NextAttemptAtUtc(3, RequestedAtUtc, nowUtc));
    }

    [Fact]
    public void An_attempt_that_would_fall_after_the_validity_does_not_happen()
    {
        var schedule = new RetrySchedule(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), validity: TimeSpan.FromMinutes(10));

        Assert.Equal(RequestedAtUtc.AddMinutes(9), schedule.NextAttemptAtUtc(5, RequestedAtUtc, RequestedAtUtc.AddMinutes(8)));
        Assert.Null(schedule.NextAttemptAtUtc(6, RequestedAtUtc, RequestedAtUtc.AddMinutes(9)));
    }

    [Fact]
    public void Work_expires_when_its_validity_is_over()
    {
        var schedule = new RetrySchedule(TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15), validity: TimeSpan.FromMinutes(10));

        Assert.False(schedule.HasExpired(RequestedAtUtc, RequestedAtUtc.AddMinutes(10).AddTicks(-1)));
        Assert.True(schedule.HasExpired(RequestedAtUtc, RequestedAtUtc.AddMinutes(10)));
    }

    [Fact]
    public void A_schedule_that_makes_no_sense_is_a_bug()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetrySchedule(TimeSpan.Zero, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetrySchedule(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetrySchedule(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), maxAttempts: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new RetrySchedule(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), validity: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RetrySchedule(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)).DelayAfter(0));
    }
}
