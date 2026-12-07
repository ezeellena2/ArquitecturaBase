using ArquitecturaBase.Domain.Delivery;

namespace ArquitecturaBase.Domain.UnitTests.Delivery;

public sealed class QueuedDeliveryTests
{
    private static readonly DateTime Now = new(2026, 10, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_claimed_delivery_cannot_be_claimed_again()
    {
        var delivery = QueuedDelivery.Create("email", "message", "encrypted", Now, Now.AddMinutes(5));
        delivery.Claim(Now);
        Assert.Equal(Now, delivery.ClaimedAtUtc);
        Assert.Throws<InvalidOperationException>(() => delivery.Claim(Now.AddSeconds(1)));
    }

    // N27 and H25: a delivery a copy could not read goes back with a wait and counts, up to its cap; only a claimed one.
    [Fact]
    public void A_delivery_a_copy_could_not_read_waits_for_another_up_to_its_cap()
    {
        var delivery = QueuedDelivery.Create("email", "message", "encrypted", Now, Now.AddMinutes(5));
        Assert.Throws<InvalidOperationException>(() => delivery.LeaveForAnotherCopy(Now.AddSeconds(30), 2));
        delivery.Claim(Now);

        Assert.True(delivery.LeaveForAnotherCopy(Now.AddSeconds(30), 2));
        Assert.Equal(((DateTime?)null, (DateTime?)Now.AddSeconds(30), 1), (delivery.ClaimedAtUtc, delivery.AvailableAtUtc, delivery.ReadFailures));
        delivery.Claim(Now.AddSeconds(30));
        Assert.True(delivery.LeaveForAnotherCopy(Now.AddSeconds(60), 2));
        delivery.Claim(Now.AddSeconds(60));
        Assert.False(delivery.LeaveForAnotherCopy(Now.AddSeconds(90), 2));
        Assert.Equal(((DateTime?)Now.AddSeconds(60), 2), (delivery.ClaimedAtUtc, delivery.ReadFailures));
    }

    // H8: a delivery the worker gives back before sending can be claimed again; one that is not claimed cannot be given back.
    [Fact]
    public void A_delivery_given_back_can_be_claimed_again()
    {
        var delivery = QueuedDelivery.Create("whatsapp-access", "message", "encrypted", Now, Now.AddMinutes(5));
        Assert.Throws<InvalidOperationException>(delivery.Release);
        delivery.Claim(Now);
        Assert.True(delivery.RetryAfter(Now, TimeSpan.FromSeconds(6)));
        delivery.Claim(Now.AddSeconds(6));

        delivery.Release();

        Assert.Equal(((DateTime?)null, (DateTime?)null, 0), (delivery.ClaimedAtUtc, delivery.AvailableAtUtc, delivery.SendFailures));
        delivery.Claim(Now.AddSeconds(7));
        Assert.Equal(Now.AddSeconds(7), delivery.ClaimedAtUtc);
    }

    // MW3: a channel with a fixed retry wait (WhatsApp access) counts each transient send failure and rejects a retry that would
    // fall at or after its expiry; waiting for a local turn (Defer) does not spend an attempt.
    [Fact]
    public void A_fixed_retry_counts_send_failures_until_expiry_while_deferring_spends_no_attempt()
    {
        var delivery = QueuedDelivery.Create("whatsapp-access", "code", "encrypted", Now, Now.AddSeconds(15));
        Assert.Throws<InvalidOperationException>(() => delivery.RetryAfter(Now, TimeSpan.FromSeconds(6)));
        Assert.Throws<InvalidOperationException>(() => delivery.Defer(Now, TimeSpan.FromSeconds(6)));

        delivery.Claim(Now);
        Assert.True(delivery.Defer(Now, TimeSpan.FromSeconds(6)));
        Assert.Equal(((DateTime?)null, (DateTime?)Now.AddSeconds(6), 0, 0),
            (delivery.ClaimedAtUtc, delivery.AvailableAtUtc, delivery.SendFailures, delivery.ReadFailures));

        delivery.Claim(Now.AddSeconds(6));
        Assert.True(delivery.RetryAfter(Now.AddSeconds(6), TimeSpan.FromSeconds(6)));
        Assert.Equal(((DateTime?)null, (DateTime?)Now.AddSeconds(12), 1, 0),
            (delivery.ClaimedAtUtc, delivery.AvailableAtUtc, delivery.SendFailures, delivery.ReadFailures));

        // At +12s, another 6s retry (+18s) would fall after ExpiresAtUtc (+15s): it stays claimed so the caller drops it as expired.
        delivery.Claim(Now.AddSeconds(12));
        Assert.False(delivery.RetryAfter(Now.AddSeconds(12), TimeSpan.FromSeconds(6)));
        Assert.Equal(((DateTime?)Now.AddSeconds(12), 1), (delivery.ClaimedAtUtc, delivery.SendFailures));
    }

    [Fact]
    public void A_deferred_delivery_that_would_wake_at_or_after_its_expiry_is_not_deferred()
    {
        var delivery = QueuedDelivery.Create("whatsapp-access", "code", "encrypted", Now, Now.AddSeconds(10));
        delivery.Claim(Now.AddSeconds(4));

        Assert.False(delivery.Defer(Now.AddSeconds(4), TimeSpan.FromSeconds(6)));
        Assert.Equal(Now.AddSeconds(4), delivery.ClaimedAtUtc);
    }

    // N5 and N8: a send that failed before the body goes back to pending; its wait doubles with each attempt (it is as long as the
    // delivery has waited so far), between the first and the longest, and it does not count as a read failure.
    [Fact]
    public void A_delivery_whose_send_failed_before_the_body_waits_longer_each_time()
    {
        var delivery = QueuedDelivery.Create("email", "message", "encrypted", Now, Now.AddDays(1));
        Assert.Throws<InvalidOperationException>(() => delivery.RetryLater(Now, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15)));
        delivery.Claim(Now);

        Assert.True(delivery.RetryLater(Now, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15)));
        Assert.Equal(((DateTime?)null, (DateTime?)Now.AddSeconds(2), 0), (delivery.ClaimedAtUtc, delivery.AvailableAtUtc, delivery.ReadFailures));

        var attempt = Now.AddSeconds(10);
        delivery.Claim(attempt);
        Assert.True(delivery.RetryLater(attempt, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15)));
        Assert.Equal(attempt.AddSeconds(10), delivery.AvailableAtUtc);

        attempt = Now.AddHours(1);
        delivery.Claim(attempt);
        Assert.True(delivery.RetryLater(attempt, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15)));
        Assert.Equal(attempt.AddMinutes(15), delivery.AvailableAtUtc);
    }

    // N5: when the next attempt would come at or after its expiry, it expired without going out: it stays claimed and the caller
    // completes it and reports it as not sent.
    [Fact]
    public void A_delivery_whose_next_attempt_would_come_after_its_expiry_is_not_retried()
    {
        var delivery = QueuedDelivery.Create("email", "message", "encrypted", Now, Now.AddMinutes(10));
        var attempt = Now.AddMinutes(5);
        delivery.Claim(attempt);

        Assert.False(delivery.RetryLater(attempt, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(15)));
        Assert.Equal(((DateTime?)attempt, (DateTime?)null), (delivery.ClaimedAtUtc, delivery.AvailableAtUtc));
    }

    [Fact]
    public void A_delivery_cannot_be_claimed_at_its_expiration()
    {
        var delivery = QueuedDelivery.Create("email", "message", "encrypted", Now, Now.AddMinutes(5));
        Assert.Throws<InvalidOperationException>(() => delivery.Claim(Now.AddMinutes(5)));
        Assert.Null(delivery.ClaimedAtUtc);
    }

    [Fact]
    public void Creation_requires_a_future_utc_expiration()
    {
        Assert.Throws<ArgumentException>(() => QueuedDelivery.Create("email", "message", "encrypted", Now, Now));
        Assert.Throws<ArgumentException>(() => QueuedDelivery.Create("email", "message", "encrypted", Now, DateTime.SpecifyKind(Now.AddMinutes(5), DateTimeKind.Unspecified)));
    }
}
