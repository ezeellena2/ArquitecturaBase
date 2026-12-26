using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace AssistantQualification;

// How channel-agent and channel-support go on after a case that fails, and when they stop. No provider, secret store or database.
internal static class CaseRunOfflineChecks
{
    public static readonly Action[] All = [Failed_case_in_the_middle_is_told_at_the_end_and_the_rest_run, Failed_reading_fails_its_case_without_interpreting_it,
        Connection_preparation_and_time_stop_the_run, Turn_that_ends_badly_by_its_answer_does_not_stop_the_run, Cases_that_go_on_do_not_continue_another_one,
        Resumed_run_with_failed_cases_is_not_good_and_only_reads];

    private static readonly string[] Three = ["one", "two", "three"];

    public static void Failed_case_in_the_middle_is_told_at_the_end_and_the_rest_run()
    {
        var ran = new List<string>();
        var (code, printed) = Run(Three, (id, _) => [Step(ran, id, id == "two" ? ["draft-no-invented-numbers", "draft-uses-expected-facts"] : [])]);
        Require(code != 0 && ran.SequenceEqual(Three) && printed.Contains("qualification-failed-cases: 1")
            && printed.Contains("qualification-failed: two [draft-no-invented-numbers, draft-uses-expected-facts]") && !printed.Any(line => line.StartsWith("qualification-stopped", StringComparison.Ordinal)));
        (code, printed) = Run(Three, (id, _) => [Step([], id, id == "three" ? [] : ["completed"])]);
        Require(code != 0 && printed.Contains("qualification-failed: one [completed]") && printed.Contains("qualification-failed: two [completed]"));
        (code, printed) = Run(Three, (id, _) => [Step([], id, [])]);
        Require(code == 0 && printed.SequenceEqual(["qualification-failed-cases: 0"]));
    }

    public static void Failed_reading_fails_its_case_without_interpreting_it()
    {
        foreach (var reading in new[] { "-audio", "-document" })
        {
            var ran = new List<string>();
            var (code, printed) = Run(Three, (id, _) => id == "two" ? [Step(ran, id + reading, ["exact-transcript"]), Step(ran, id, [])] : [Step(ran, id, [])]);
            Require(code != 0 && ran.SequenceEqual(["one", "two" + reading, "three"]) && printed.Contains("qualification-failed: two in two" + reading + " [exact-transcript]"));
        }
        // One that is read well is interpreted.
        var good = new List<string>();
        Require(Run(["one"], (id, _) => [Step(good, id + "-audio", []), Step(good, id, [])]).Code == 0 && good.SequenceEqual(["one-audio", "one"]));
    }

    public static void Connection_preparation_and_time_stop_the_run()
    {
        foreach (var (state, code, steps, reason) in new (string, string?, int, string)[]
        {
            ("failed", AiAssistantErrors.ProviderLimited.Code, 1, "connection"), ("failed", AiAssistantErrors.ProviderUnavailable.Code, 1, "connection"),
            ("failed", AiAssistantErrors.ProviderCredentialRejected.Code, 1, "connection"), ("failed", AiAssistantErrors.ProviderModelRejected.Code, 1, "connection"),
            ("failed", AiAssistantErrors.ProviderRejected.Code, 1, "connection"), ("uncertain", AiAssistantErrors.ProviderUncertain.Code, 1, "connection"),
            ("failed", AiAssistantErrors.ConnectionChanged.Code, 0, "connection"), ("failed", "Ai.Assistant.ProviderSomethingNew", 2, "connection"),
            ("expired", AiAssistantErrors.Expired.Code, 0, "time"), ("failed", AiAssistantErrors.Expired.Code, 2, "time"), ("canceled", AiAssistantErrors.Canceled.Code, 1, "time"),
            ("failed", AiAssistantErrors.ContentUnavailable.Code, 0, "preparation"), ("failed", AiAssistantErrors.ExecutionFailed.Code, 0, "preparation"),
        })
        {
            var ran = new List<string>();
            var (exit, printed) = Run(["one", "two", "three", "four"], (id, _) => [() => { ran.Add(id); return Task.FromResult(id == "two" ? Turn(id, state, code, steps) : id == "one" ? new CaseStep(id, ["draft-mentions-expected"]) : new CaseStep(id, [])); }]);
            Require(exit != 0 && ran.SequenceEqual(["one", "two"]) && printed.Contains("qualification-stopped: two " + reason + " " + code)
                && printed.Contains("qualification-failed: one [draft-mentions-expected]") && printed.Contains("qualification-not-run: three, four"));
        }
        // Only a rejection tells the model's answer from the provider's by its usage: any other provider's code stops, also with it known.
        foreach (var code in new[] { AiAssistantErrors.ProviderLimited.Code, "Ai.Assistant.ProviderSomethingNew" })
            Require(Turn("one", "failed", code, 1, usageUnknown: false).StoppedBy == "connection " + code);
        // The app did not prepare the turn: it never reached the engine.
        Require(Run(Three, (id, _) => [() => Task.FromResult(new CaseStep(id, [], "preparation context-differs"))]).Printed.Contains("qualification-stopped: one preparation context-differs"));
        InvalidOperationException rejected = new("rejected") { Data = { [QualificationRejections.CodeKey] = "Ai.Assistant.QuotaExceeded" } };
        InvalidOperationException unavailable = new("rejected") { Data = { [QualificationRejections.CodeKey] = AiAssistantErrors.Unavailable.Code } };
        foreach (var (error, reason) in new (Exception, string)[] { (new TimeoutException(), "time TimeoutException"), (new OperationCanceledException(), "time OperationCanceledException"),
            (rejected, "preparation Ai.Assistant.QuotaExceeded"), (unavailable, "connection Ai.Assistant.Unavailable"), (new JsonException("secret"), "error JsonException") })
        {
            Exception? thrown = null;
            var printed = Printed(() =>
            {
                try { QualificationCaseRun.RunAsync(Three, id => id, (id, _) => [() => id == "two" ? throw error : Task.FromResult(new CaseStep(id, ["completed"]))]).GetAwaiter().GetResult(); }
                catch (Exception caught) { thrown = caught; }
            });
            Require(ReferenceEquals(thrown, error) && printed.Contains("qualification-stopped: two " + reason) && printed.Contains("qualification-failed: one [completed]")
                && printed.Contains("qualification-not-run: three") && !printed.Any(line => line.Contains("secret", StringComparison.Ordinal)));
        }
    }

    public static void Turn_that_ends_badly_by_its_answer_does_not_stop_the_run()
    {
        foreach (var code in new[] { AiAssistantErrors.InvalidOutput, AiAssistantErrors.ToolRejected, AiAssistantErrors.LimitExceeded, AiAssistantErrors.ProposalTooLarge,
            AiAssistantErrors.ProviderIncomplete, AiAssistantErrors.ExecutionFailed })
        {
            var ran = new List<string>();
            var (exit, printed) = Run(Three, (id, _) => [() => { ran.Add(id); return Task.FromResult(id == "two" ? Turn(id, "failed", code.Code, 1) : Turn(id, "completed", null, 1)); }]);
            Require(exit != 0 && ran.SequenceEqual(Three) && printed.Contains("qualification-failed: two [completed]") && printed.Contains("qualification-failed-cases: 1"));
        }
        // The model answered and refused, which its known usage tells: the case failed. A request the provider rejected has none, and stops above.
        var after = new List<string>();
        var (code3, told) = Run(Three, (id, _) => [() => { after.Add(id); return Task.FromResult(id == "two" ? Turn(id, "failed", AiAssistantErrors.ProviderRejected.Code, 1, usageUnknown: false) : Turn(id, "completed", null, 1)); }]);
        Require(code3 != 0 && after.SequenceEqual(Three) && told.Contains("qualification-failed: two [completed]") && told.Contains("qualification-failed-cases: 1"));
        // A completed turn whose answer the engine does not give back, because it cites what it did not read: also the model's.
        InvalidOperationException refused = new("refused") { Data = { [QualificationRejections.CodeKey] = AiAssistantErrors.InvalidOutput.Code } };
        var rest = new List<string>();
        var (code2, said) = Run(Three, (id, _) => [() => { rest.Add(id); return id == "two" ? throw refused : Task.FromResult(new CaseStep(id, [])); }]);
        Require(code2 != 0 && rest.SequenceEqual(Three) && said.Contains("qualification-failed: two [Ai.Assistant.InvalidOutput]"));
    }

    // Nothing of a case reaches the next one: neither set has a case that continues another, so each turn opens its conversation. The
    // daily quotas are counted with every case run (Agent_set_keeps… and Support_contexts_stay…).
    public static void Cases_that_go_on_do_not_continue_another_one()
    {
        foreach (var file in new[] { Program.AgentCasesFile, QualificationSupportRequests.CaseFile })
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", file)));
            Require(!document.RootElement.GetProperty("cases").EnumerateArray().Any(item => item.EnumerateObject().Any(property =>
                property.Name.Contains("continues", StringComparison.OrdinalIgnoreCase) || property.Name.Contains("previous", StringComparison.OrdinalIgnoreCase))));
        }
        Require(!typeof(AgentCase).GetProperties().Concat(typeof(SupportRequestCase).GetProperties())
            .Any(property => property.Name.Contains("Continues", StringComparison.Ordinal) || property.Name.Contains("Previous", StringComparison.Ordinal)));
    }

    public static void Resumed_run_with_failed_cases_is_not_good_and_only_reads()
    {
        var folder = Directory.CreateTempSubdirectory("case-run-").FullName;
        try
        {
            var settings = new QualificationSettings("offline_run", folder, folder, "", "", "");
            string? Verdict(string id, params CheckEvidence[] checks)
            {
                if (checks.Length > 0)
                    EvidenceWriter.WriteAsync(Path.Combine(folder, id + ".evidence.json"), new(id, "whatsapp-assistant", "es", "completed", "m", "c", "h", null, null, null, null, null, "h", [], "h",
                        1, 1, 1, new(null, null, true), 1, null, null, null, checks, "a"), CancellationToken.None).GetAwaiter().GetResult();
                return QualificationCaseRun.NotPassedAsync(settings, id, CancellationToken.None).GetAwaiter().GetResult();
            }
            Require(Verdict("good", new CheckEvidence("completed", true)) is null
                && Verdict("bad", new("completed", true), new("draft-no-invented-numbers", false)) == "checks-failed [draft-no-invented-numbers]"
                && Verdict("late") == "not-checked");
        }
        finally { Directory.Delete(folder, recursive: true); }

        var person = Guid.NewGuid();
        var entry = new QualificationLedgerEntry("bad", Guid.NewGuid(), person, null, null, "accepted")
        {
            OperationKind = "channel", ChannelId = "whatsapp-assistant", Culture = "es", SubjectUserId = person, ChannelKind = "agent", InteractionMode = AssistantInteractionMode.Assistant,
        };
        var operations = new ReadOnlyOperations();
        var status = new StatusRunner(new QualificationCurrentUser(), null!, operations, new QualificationUpdates(new SilentHub(), TimeProvider.System), null!, null!);
        Require(status.WaitNeutralAsync(entry, CancellationToken.None).GetAwaiter().GetResult()?.State == "completed" && operations.Reads == 1);
    }

    private static CaseStep Turn(string id, string state, string? code, int steps, bool usageUnknown = true) => CaseStep.From(id, new(Guid.NewGuid(), state, null, null, code),
        new(steps, 0, 0, usageUnknown ? null : 900, usageUnknown ? null : 12, usageUnknown, null, new("connection", 1, "hash", "capabilities-v1", 1, "whatsapp-assistant"), []), [new("completed", state == "completed")]);

    private static Func<Task<CaseStep>> Step(List<string> ran, string id, string[] failed) => () => { ran.Add(id); return Task.FromResult(new CaseStep(id, failed)); };

    private static (int Code, string[] Printed) Run(string[] cases, Func<string, int, IReadOnlyList<Func<Task<CaseStep>>>> steps)
    {
        var code = -1;
        var printed = Printed(() => code = QualificationCaseRun.RunAsync(cases, id => id, steps).GetAwaiter().GetResult());
        return (code, printed);
    }

    private static string[] Printed(Action run)
    {
        var output = Console.Out;
        using var printed = new StringWriter();
        try { Console.SetOut(printed); run(); }
        finally { Console.SetOut(output); }
        return printed.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    // A Get and nothing else: any call that could reach the provider fails the check.
    private sealed class ReadOnlyOperations : IAssistantOperations
    {
        public int Reads { get; private set; }
        public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Not a read.");
        public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException("Not a read.");
        public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken) => throw new InvalidOperationException("Not a read.");
        public Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult<Result<AssistantOperationResponse>>(new AssistantOperationResponse(requestId, "completed", null, null, null));
        }
    }

    private sealed class SilentHub : ILiveNoticeHub, IAsyncDisposable
    {
        public Result CheckCapacity(Guid userId) => Result.Success();
        public Result<LiveNoticeStreamResponse> TryOpen(Guid userId, IReadOnlySet<string> effectivePermissions, DateTimeOffset? sessionExpiresAtUtc, LiveNoticeResumePoint? resumeFrom = null) =>
            new LiveNoticeStreamResponse(System.Threading.Channels.Channel.CreateUnbounded<LiveNoticeFrame>().Reader.ReadAllAsync(), this);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static void Require(bool valid) { if (!valid) throw new InvalidOperationException("Offline case run check failed."); }
}
