using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiConnectionCheckTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 15, 0, 0, DateTimeKind.Utc);

    private static AiConnectionCheck Start() =>
        AiConnectionCheck.Start(Guid.NewGuid(), Guid.NewGuid(), AiProvider.Gemini, "gemini-2.5-flash", null, 4, Now);

    [Fact]
    public void A_check_starts_pending_for_the_saved_connection_without_any_step()
    {
        var check = Start();

        Assert.Equal(AiConnectionCheckState.Pending, check.State);
        Assert.Equal((AiConnectionCheckStep.NotRun, AiConnectionCheckStep.NotRun, AiConnectionCheckStep.NotRun),
            (check.ConnectionStep, check.ToolCallStep, check.ToolResultStep));
        Assert.Equal((AiProvider.Gemini, "gemini-2.5-flash", 4L), (check.Provider, check.Model, check.ConnectionRevision));
        Assert.Null(check.FinishedAtUtc);
    }

    [Fact]
    public void Every_step_passed_completes_the_check_with_its_usage()
    {
        var check = Start();

        var result = check.Complete(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, null, 40, 12, Now.AddSeconds(3));

        Assert.True(result.IsSuccess);
        Assert.Equal(AiConnectionCheckState.Passed, check.State);
        Assert.Equal((40L, 12L), (check.InputTokens!.Value, check.OutputTokens!.Value));
        Assert.Equal(Now.AddSeconds(3), check.FinishedAtUtc);
    }

    [Fact]
    public void A_failed_step_keeps_the_code_and_the_steps_after_it_not_run()
    {
        var check = Start();

        check.Complete(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun, "Ai.Assistant.InvalidOutput", 30, null, Now);

        Assert.Equal(AiConnectionCheckState.Failed, check.State);
        Assert.Equal("Ai.Assistant.InvalidOutput", check.FailureCode);
        Assert.Null(check.OutputTokens);
    }

    [Fact]
    public void An_uncertain_call_is_recorded_as_such_and_never_completes_again()
    {
        var check = Start();

        Assert.True(check.MarkUncertain("Ai.Assistant.ProviderUncertain", Now).IsSuccess);
        var again = check.Complete(AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, null, 1, 1, Now);

        Assert.Equal(AiConnectionCheckState.Uncertain, check.State);
        Assert.Equal(AiConnectionCheckErrors.AlreadyFinished, again.Error);
    }

    [Fact]
    public void A_pending_check_reads_uncertain_once_its_deadline_passed()
    {
        var check = Start();

        Assert.Equal(AiConnectionCheckState.Pending, check.StateAt(Now.Add(AiConnectionCheck.Deadline)));
        Assert.Equal(AiConnectionCheckState.Uncertain, check.StateAt(Now.Add(AiConnectionCheck.Deadline).AddTicks(1)));
    }

    [Fact]
    public void Inconsistent_steps_are_rejected()
    {
        var check = Start();

        var result = check.Complete(AiConnectionCheckStep.Failed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.NotRun, "x", null, null, Now);

        Assert.Equal(AiConnectionCheckErrors.Invalid, result.Error);
        Assert.Equal(AiConnectionCheckState.Pending, check.State);
    }
}
