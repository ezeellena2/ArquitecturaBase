using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace AssistantQualification;

// One call of a case to the engine, once its evidence is saved: the fixed ids of the checks that failed and, when it was not the answer
// what failed, why the run cannot go on.
internal sealed record CaseStep(string Id, IReadOnlyList<string> Failed, string? StoppedBy = null)
{
    public static CaseStep From(string id, AssistantOperationResponse result, TurnMetadata metadata, IReadOnlyList<CheckEvidence> checks) =>
        new(id, [.. checks.Where(check => !check.Passed).Select(check => check.Id)], QualificationCaseRun.StopReason(result.State, result.FailureCode, metadata.ProviderSteps, metadata.UsageUnknown));
}

/// <summary>
/// The cases of channel-agent and channel-support, which do not depend on each other: one whose answer fails a check is told at the end
/// and the next one runs. The run stops only when the connection, the preparation of a case or the time fails; then it also says which
/// cases did not run. It prints ids of cases and checks and stable codes, never an answer.
/// </summary>
internal static class QualificationCaseRun
{
    private const string Provider = "Ai.Assistant.Provider";

    /// <summary>The exit code: zero only when every case ran and passed. A step that fails leaves out the ones after it of its case.</summary>
    public static async Task<int> RunAsync<T>(IReadOnlyList<T> cases, Func<T, string> id, Func<T, int, IReadOnlyList<Func<Task<CaseStep>>>> steps)
    {
        var failed = new List<string>();
        void Report(int ran, string? stoppedBy)
        {
            if (stoppedBy is not null) Console.WriteLine("qualification-stopped: " + id(cases[ran]) + " " + stoppedBy);
            Console.WriteLine("qualification-failed-cases: " + failed.Count);
            foreach (var line in failed) Console.WriteLine("qualification-failed: " + line);
            if (stoppedBy is not null) Console.WriteLine("qualification-not-run: " + string.Join(", ", cases.Skip(ran + 1).Select(id).DefaultIfEmpty("-")));
        }

        for (var index = 0; index < cases.Count; index++)
        {
            try
            {
                foreach (var step in steps(cases[index], index))
                {
                    var done = await step();
                    if (done.StoppedBy is not null)
                    {
                        Report(index, done.StoppedBy);
                        return 1;
                    }

                    if (done.Failed.Count == 0) continue;
                    var name = id(cases[index]);
                    failed.Add(name + (done.Id == name ? "" : " in " + done.Id) + " [" + string.Join(", ", done.Failed) + "]");
                    break;
                }
            }
            // The turn ended and the engine does not give its answer back: it is not valid, as one that ended so.
            catch (InvalidOperationException error) when (error.Data[QualificationRejections.CodeKey] is string code && code == AiAssistantErrors.InvalidOutput.Code)
            {
                failed.Add(id(cases[index]) + " [" + code + "]");
            }
            catch (Exception error)
            {
                Report(index, StopReason(error));
                throw;
            }
        }

        Report(cases.Count, null);
        return failed.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// Why a turn that ended stops the run, or null when what it ended with is the model's: a completed one, or an answer the server did
    /// not take (invalid, incomplete, over the limits) or in which it refused. The engine gives a refusal the code of a request the provider
    /// rejected, and only the refusal has its usage known. A provider's code this does not know is the connection's.
    /// </summary>
    public static string? StopReason(string state, string? code, int providerSteps, bool usageUnknown)
    {
        if (state == "completed") return null;
        var refused = code == AiAssistantErrors.ProviderRejected.Code && !usageUnknown;
        var reason = state == "uncertain" || code is null || code == AiAssistantErrors.ConnectionChanged.Code || code == AiAssistantErrors.Unavailable.Code
                || code.StartsWith(Provider, StringComparison.Ordinal) && code != AiAssistantErrors.ProviderIncomplete.Code && !refused ? "connection"
            : state is "expired" or "canceled" || code == AiAssistantErrors.Expired.Code || code == AiAssistantErrors.Canceled.Code
                || code == AiAssistantErrors.Interrupted.Code ? "time"
            : providerSteps == 0 ? "preparation" : null;
        return reason is null ? null : reason + " " + (code ?? state);
    }

    // A call the engine rejected says its code; anything else is a failure of the harness or its database, also while it prepares a case.
    private static string StopReason(Exception error) => error switch
    {
        TimeoutException or OperationCanceledException => "time " + error.GetType().Name,
        _ when error.Data[QualificationRejections.CodeKey] is string code => StopReason("failed", code, 0, usageUnknown: true)!,
        _ => "error " + error.GetType().Name,
    };

    /// <summary>What the saved evidence of a case says against it, or null when all its checks passed: a resumed run does not check again.</summary>
    public static async Task<string?> NotPassedAsync(QualificationSettings settings, string caseId, CancellationToken ct)
    {
        var path = Path.Combine(settings.OutputDirectory, caseId + ".evidence.json");
        if (!File.Exists(path)) return "not-checked";
        var evidence = JsonSerializer.Deserialize<CaseEvidence>(await File.ReadAllBytesAsync(path, ct), JsonSerializerOptions.Web);
        string[] failed = evidence is null ? ["unreadable"] : [.. evidence.Checks.Where(check => !check.Passed).Select(check => check.Id)];
        return failed.Length == 0 ? null : "checks-failed [" + string.Join(", ", failed) + "]";
    }
}
