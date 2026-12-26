using System.Text.Encodings.Web;
using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;

namespace AssistantQualification;

// What is known of a turn when it ends or stops: what the engine answered last, the observed turn with its checks, and why it stopped.
internal sealed record PrivateReply(AssistantOperationResponse? Result, TurnMetadata? Metadata = null, IReadOnlyList<CheckEvidence>? Checks = null, string? StoppedBy = null);

/// <summary>
/// What the model answered in each case of channel-agent and channel-support, in clear, so a failed check is understood without paying for
/// another run. The people and the business are fictitious. It stays in the run's folder, always outside a repository, and never goes to
/// the evidence or the console. Only the fields named here are written: never a setting, a header or the message of an exception.
/// </summary>
internal static class QualificationPrivateReplies
{
    public const string Folder = "private-replies";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static bool Keeps(string caseSet) => caseSet == "channel-agent" || caseSet == QualificationSupportRequests.CaseSetName;

    /// <summary>Stops a set that keeps its replies when its output is inside the repository of the run or any other one.</summary>
    public static void RequireOutsideRepository(QualificationSettings settings, string caseSet)
    {
        if (!Keeps(caseSet)) return;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.RepositoryRoot));
        for (var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.OutputDirectory))); folder is not null; folder = folder.Parent)
        {
            if (!string.Equals(folder.FullName, root, StringComparison.OrdinalIgnoreCase) && !Path.Exists(Path.Combine(folder.FullName, ".git"))) continue;
            Console.Error.WriteLine("qualification-output-inside-a-repository");
            throw new InvalidOperationException("The output directory of this set must be outside the repository.");
        }
    }

    /// <summary>Runs a turn and writes what it left before giving it back, also when it does not end: then with what was last observed.</summary>
    public static async Task<T> KeepAsync<T>(QualificationSettings settings, string caseId, string question, Func<AssistantOperationResponse?> last,
        Func<Task<T>> run, Func<T, PrivateReply> reply)
    {
        T observed;
        try { observed = await run(); }
        catch (Exception error)
        {
            await WriteAsync(settings, caseId, question, new(last(), StoppedBy: Reason(error)));
            throw;
        }

        await WriteAsync(settings, caseId, question, reply(observed));
        return observed;
    }

    // The stable code of a rejected call, or the type of the exception: its message can carry a value of the configuration.
    private static string Reason(Exception error) => error.Data[QualificationRejections.CodeKey] as string ?? error.GetType().Name;

    // Without the token of the run: a run that ran out of time still leaves what it knew.
    private static async Task WriteAsync(QualificationSettings settings, string caseId, string question, PrivateReply reply)
    {
        var directory = Directory.CreateDirectory(Path.Combine(settings.OutputDirectory, Folder)).FullName;
        var content = JsonSerializer.Serialize(new
        {
            caseId,
            question,
            state = reply.Result?.State ?? "not-observed",
            failureCode = reply.Result?.FailureCode,
            stoppedBy = reply.StoppedBy,
            failed = reply.Checks?.Where(check => !check.Passed).Select(check => check.Id),
            tools = reply.Metadata?.Capabilities.Select(tool => tool.Id + "@" + tool.Version + " " + tool.State),
            answer = reply.Result?.PersonalAnswer?.Text,
            heard = reply.Result?.NormalizedAudio?.Text,
            read = reply.Result?.DocumentReading?.Text,
            proposals = reply.Result?.Proposals.Select(proposal => new { capability = proposal.Capability.Id + "@" + proposal.Capability.Version, payload = (object)proposal.Payload }),
        }, Options);
        await File.WriteAllTextAsync(Path.Combine(directory, caseId + ".json"), content + "\n", CancellationToken.None);
    }
}
