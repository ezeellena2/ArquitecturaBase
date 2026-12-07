using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

/// <summary>
/// ADR 0039 (MW2c): el cierre de un turno a su hora. El aviso programado cierra el turno que sigue sin cerrar: uno pendiente que
/// esperó lugar más de lo permitido, o uno en curso pasado su plazo y la gracia; y su canal se entera en la misma unidad de trabajo.
/// Uno que todavía no vence, o que ya cerró, queda como está y no avisa de nuevo.
/// </summary>
public sealed partial class AiAssistantDispatchServiceTests
{
    [Fact]
    public async Task A_running_turn_past_its_deadline_and_grace_expires_and_wakes_its_channel()
    {
        var host = new NeutralHost(false);
        host.Clock.Advance(TimeSpan.FromSeconds(90 + 15));
        host.CompletionSignal.BeforeNotify = () => Assert.True(host.Work.InTransaction);

        Assert.True((await host.Service.ExpireAsync(host.Claim.TurnId, Ct)).IsSuccess);

        Assert.Equal(AiAssistantTurnState.Expired, host.Store.Turn.State);
        Assert.Equal("fixture-manual", Assert.Single(host.CompletionSignal.Channels));
        Assert.Equal(1, host.Work.Commits);
    }

    [Fact]
    public async Task A_running_turn_within_its_grace_stays_running_and_wakes_nobody()
    {
        var host = new NeutralHost(false);
        host.Clock.Advance(TimeSpan.FromSeconds(90 + 14));

        Assert.True((await host.Service.ExpireAsync(host.Claim.TurnId, Ct)).IsSuccess);

        Assert.Equal(AiAssistantTurnState.Running, host.Store.Turn.State);
        Assert.Empty(host.CompletionSignal.Channels);
    }

    [Fact]
    public async Task A_pending_turn_that_waited_past_its_time_expires_and_wakes_its_channel()
    {
        var host = new NeutralHost(false);
        Assert.True((await host.Service.ReleaseAsync(host.Claim, Ct)).Value);
        host.Clock.Advance(TimeSpan.FromSeconds(120));

        Assert.True((await host.Service.ExpireAsync(host.Claim.TurnId, Ct)).IsSuccess);

        Assert.Equal(AiAssistantTurnState.Expired, host.Store.Turn.State);
        Assert.Equal("fixture-manual", Assert.Single(host.CompletionSignal.Channels));
    }

    [Fact]
    public async Task A_turn_that_already_closed_is_not_announced_again()
    {
        var host = new NeutralHost(false);
        Assert.True((await host.Service.FailAsync(host.Claim, "Fixture.ProviderFailed", false, Ct)).IsSuccess);
        host.Clock.Advance(TimeSpan.FromHours(1));

        Assert.True((await host.Service.ExpireAsync(host.Claim.TurnId, Ct)).IsSuccess);

        Assert.Equal(AiAssistantTurnState.Failed, host.Store.Turn.State);
        Assert.Single(host.CompletionSignal.Channels);
    }

    [Fact]
    public async Task Claiming_a_turn_schedules_its_close_for_its_deadline_and_grace()
    {
        var host = new Host();
        var pending = host.AddPending();

        var claimed = await host.Service.ClaimAsync(Ct);

        Assert.Equal(pending.Id, claimed.Value!.TurnId);
        Assert.Equal((pending.Id, AiAssistantTurnState.Running), Assert.Single(host.Store.ScheduledExpiries));
    }

    [Fact]
    public async Task A_claim_without_work_schedules_nothing()
    {
        var host = new Host();

        Assert.Null((await host.Service.ClaimAsync(Ct)).Value);

        Assert.Empty(host.Store.ScheduledExpiries);
    }

    [Fact]
    public async Task An_unknown_turn_changes_nothing()
    {
        var host = new NeutralHost(false);
        host.Clock.Advance(TimeSpan.FromHours(1));

        Assert.True((await host.Service.ExpireAsync(Guid.NewGuid(), Ct)).IsSuccess);

        Assert.Equal(AiAssistantTurnState.Running, host.Store.Turn.State);
        Assert.Empty(host.CompletionSignal.Channels);
    }
}
