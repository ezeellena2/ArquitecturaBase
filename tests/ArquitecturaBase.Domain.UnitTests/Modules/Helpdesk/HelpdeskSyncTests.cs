using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

/// <summary>La consulta a Jira de la instalación: una por minuto, desde la anterior con un margen, y su resultado.</summary>
public sealed class HelpdeskSyncTests
{
    private static readonly DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_pending_round_is_coalesced_and_a_stale_completion_cannot_clear_a_replacement()
    {
        var sync = HelpdeskSync.Create();
        var firstId = Guid.CreateVersion7();
        var renewedId = Guid.CreateVersion7();

        Assert.True(sync.TryRequest(firstId, Now, targetDue: false));
        Assert.False(sync.TryRequest(Guid.CreateVersion7(), Now.AddMinutes(1), targetDue: true));
        var renewedAt = Now + HelpdeskSync.PendingLifetime;
        Assert.True(sync.TryRequest(renewedId, renewedAt, targetDue: true));
        Assert.False(sync.FinishRequest(firstId, failed: true));
        Assert.Equal(renewedId, sync.PendingRequestId);
        Assert.True(sync.FinishRequest(renewedId, failed: false));
        Assert.Null(sync.PendingRequestId);
        Assert.False(sync.LastQueryFailed);
        Assert.Equal(0L, sync.SyncRevision);
    }

    [Fact]
    public void The_scheduled_query_counts_only_recent_activity_until_an_hour_passed_since_the_last_query()
    {
        Assert.Null(HelpdeskSync.ScheduledActivitySince(null, Now));
        Assert.Equal(Now - HelpdeskSync.ActivityWindow, HelpdeskSync.ScheduledActivitySince(Now.AddMinutes(-2), Now));
        Assert.Equal(Now - HelpdeskSync.ActivityWindow,
            HelpdeskSync.ScheduledActivitySince(Now - HelpdeskSync.IdleQueryInterval + TimeSpan.FromSeconds(1), Now));
        Assert.Null(HelpdeskSync.ScheduledActivitySince(Now - HelpdeskSync.IdleQueryInterval, Now));
        Assert.Equal(TimeSpan.FromDays(1), HelpdeskSync.ActivityWindow);
        Assert.Equal(TimeSpan.FromHours(1), HelpdeskSync.IdleQueryInterval);
    }

    [Fact]
    public void The_first_query_looks_at_every_ticket()
    {
        var sync = HelpdeskSync.Create();

        var window = sync.Start(Now);

        Assert.True(window.IsSuccess);
        Assert.Null(window.Value);
        Assert.Equal(Now, sync.QueriedAtUtc);
    }

    [Fact]
    public void A_second_query_in_the_same_minute_does_not_start_and_changes_nothing()
    {
        var sync = HelpdeskSync.Create();
        sync.Start(Now);

        var again = sync.Start(Now.AddSeconds(59));

        Assert.Equal("Helpdesk.Sync.NotDue", again.Error.Code);
        Assert.Equal(Now, sync.QueriedAtUtc);
        Assert.True(sync.Start(Now.AddMinutes(1)).IsSuccess);
    }

    [Fact]
    public void After_a_completed_query_the_next_one_looks_back_to_its_start_with_the_margin()
    {
        var sync = HelpdeskSync.Create();
        sync.Start(Now);
        Assert.True(sync.Complete(Now));

        var window = sync.Start(Now.AddMinutes(10).AddSeconds(20));

        Assert.Equal(16, window.Value);
        Assert.Equal(Now, sync.CheckedUpToUtc);
    }

    [Fact]
    public void The_window_is_never_shorter_than_the_margin()
    {
        var sync = HelpdeskSync.Create();
        sync.Start(Now);
        sync.Complete(Now);

        Assert.Equal((int)HelpdeskSync.SearchMargin.TotalMinutes + 1, sync.Start(Now.AddMinutes(1)).Value);
    }

    [Fact]
    public void A_failed_query_keeps_the_previous_start_and_is_remembered_until_one_completes()
    {
        var sync = HelpdeskSync.Create();
        sync.Start(Now);
        sync.Complete(Now);
        sync.Start(Now.AddMinutes(2));

        sync.Fail(Now.AddMinutes(2));

        Assert.True(sync.LastQueryFailed);
        Assert.Equal(Now, sync.CheckedUpToUtc);
        sync.Start(Now.AddMinutes(4));
        Assert.True(sync.Complete(Now.AddMinutes(4)));
        Assert.False(sync.LastQueryFailed);
    }

    [Fact]
    public void An_older_query_that_answers_after_a_newer_one_is_dropped_and_does_not_hide_the_newer_result()
    {
        var sync = HelpdeskSync.Create();
        sync.Start(Now);
        sync.Start(Now.AddMinutes(1));
        Assert.True(sync.Complete(Now.AddMinutes(1)));

        Assert.False(sync.Complete(Now));
        sync.Fail(Now);

        Assert.Equal(Now.AddMinutes(1), sync.CheckedUpToUtc);
        Assert.False(sync.LastQueryFailed);
    }
}
