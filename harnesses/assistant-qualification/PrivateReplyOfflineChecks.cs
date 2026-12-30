using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace AssistantQualification;

// The private file with what each case answered: whole, before the run can stop, also for a turn that did not end, and never with a
// setting. No provider, secret store or database.
internal static class PrivateReplyOfflineChecks
{
    public static readonly Action[] All = [Private_reply_is_whole_before_the_case_can_stop_the_run, Private_reply_of_a_turn_that_stops_keeps_what_is_known,
        Private_reply_never_has_a_setting_and_prints_nothing, Private_replies_stop_an_output_inside_a_repository];

    private static readonly bool[] Outcomes = [true, false];

    private const string Question = "¿Tienen estacionamiento?";
    private const string Secret = "Host=db;Password=fictitious-secret";
    private const string Answer = "No tengo ese dato.\n«Más» & 'otras' <cosas>: 10 %.";

    public static void Private_reply_is_whole_before_the_case_can_stop_the_run() => WithFolder(async folder =>
    {
        var settings = Settings(folder, folder);
        var turn = Guid.NewGuid();
        var draft = new AssistantObservedProposal(turn, Guid.NewGuid(), new(AgentOracle.Draft, 2),
            new WhatsAppAssistantDraftPayload("fallback", null, null, Answer, "Public reason.", [], []), AssistantCapabilityRole.None);
        var result = new AssistantOperationResponse(turn, "completed", draft, null, null) { Proposals = [draft], PersonalAnswer = new("Ayer vendieron 318.") };
        foreach (var passed in Outcomes)
        {
            var id = "offline-" + (passed ? "good" : "bad");
            var observed = await QualificationPrivateReplies.KeepAsync(settings, id, Question, () => null, () => Task.FromResult(result),
                item => new(item, Metadata(), [new("completed", true), new("draft-says-it-does-not-know", passed)]));
            // Whoever runs the case has it only now, so nothing can stop the run before this file.
            var reply = Read(folder, id);
            Require(observed == result && reply.GetProperty("question").GetString() == Question && reply.GetProperty("state").GetString() == "completed"
                && reply.GetProperty("proposals")[0].GetProperty("payload").GetProperty("text").GetString() == Answer
                && reply.GetProperty("answer").GetString() == "Ayer vendieron 318."
                && reply.GetProperty("tools")[0].GetString() == "whatsapp.draft-reply@2 complete"
                && reply.GetProperty("failed").EnumerateArray().Select(item => item.GetString()).SequenceEqual(passed ? [] : ["draft-says-it-does-not-know"]));
        }
    });

    public static void Private_reply_of_a_turn_that_stops_keeps_what_is_known() => WithFolder(async folder =>
    {
        var settings = Settings(folder, folder);
        async Task<JsonElement> Stopped(string id, AssistantOperationResponse? last, Exception error)
        {
            Exception? thrown = null;
            try { await QualificationPrivateReplies.KeepAsync<AssistantOperationResponse>(settings, id, Question, () => last, () => throw error, item => new(item)); }
            catch (Exception caught) { thrown = caught; }
            Require(ReferenceEquals(thrown, error));
            return Read(folder, id);
        }
        static bool Is(JsonElement reply, string state, string stoppedBy) => reply.GetProperty("question").GetString() == Question
            && reply.GetProperty("state").GetString() == state && reply.GetProperty("stoppedBy").GetString() == stoppedBy;
        Require(Is(await Stopped("offline-late", new(Guid.NewGuid(), "running", null, null, null), new TimeoutException()), "running", "TimeoutException"));
        Require(Is(await Stopped("offline-cancelled", null, new OperationCanceledException()), "not-observed", "OperationCanceledException"));
        var output = Console.Out;
        InvalidOperationException rejected;
        try { Console.SetOut(TextWriter.Null); rejected = QualificationRejections.Stop("offline", Error.Validation("Ai.Assistant.Offline", Secret)); }
        finally { Console.SetOut(output); }
        Require(Is(await Stopped("offline-rejected", null, rejected), "not-observed", "Ai.Assistant.Offline"));
        // It ended, and what stopped the case came after.
        var ended = await Stopped("offline-ended", new(Guid.NewGuid(), "failed", null, null, "Ai.Assistant.ProviderUncertain"), new JsonException());
        Require(Is(ended, "failed", "JsonException") && ended.GetProperty("failureCode").GetString() == "Ai.Assistant.ProviderUncertain");
        // The app did not prepare the turn: nothing was thrown nor sent.
        await QualificationPrivateReplies.KeepAsync<AssistantOperationResponse?>(settings, "offline-not-prepared", Question, () => null,
            () => Task.FromResult<AssistantOperationResponse?>(null), _ => new(null, StoppedBy: "context-differs"));
        Require(Is(Read(folder, "offline-not-prepared"), "not-observed", "context-differs"));
    });

    public static void Private_reply_never_has_a_setting_and_prints_nothing() => WithFolder(async folder =>
    {
        var (output, errors) = (Console.Out, Console.Error);
        using var printed = new StringWriter();
        try
        {
            Console.SetOut(printed);
            Console.SetError(printed);
            var settings = Settings(folder, folder);
            await QualificationPrivateReplies.KeepAsync(settings, "offline-ended", Question, () => null,
                () => Task.FromResult(new AssistantOperationResponse(Guid.NewGuid(), "completed", null, null, null) { PersonalAnswer = new(Answer) }), item => new(item, Metadata(), []));
            try
            {
                await QualificationPrivateReplies.KeepAsync<AssistantOperationResponse>(settings, "offline-stopped", Question, () => null,
                    () => throw new InvalidOperationException("Authorization: Bearer " + Secret, new InvalidOperationException(Secret)), item => new(item));
            }
            catch (InvalidOperationException) { }
        }
        finally { Console.SetOut(output); Console.SetError(errors); }
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
        Require(printed.ToString().Length == 0 && files.Length == 2 && files.All(file => File.ReadAllText(file) is var text
            && !text.Contains("fictitious-secret", StringComparison.Ordinal) && !text.Contains("Bearer", StringComparison.Ordinal) && !text.Contains("amqp", StringComparison.Ordinal)));
    });

    public static void Private_replies_stop_an_output_inside_a_repository() => WithFolder(folder =>
    {
        var repository = Directory.CreateDirectory(Path.Combine(folder, "repo")).FullName;
        var other = Path.Combine(folder, "other");
        Directory.CreateDirectory(Path.Combine(other, ".git"));
        bool Stops(string output, string set = "channel-agent")
        {
            var errors = Console.Error;
            try { Console.SetError(TextWriter.Null); QualificationPrivateReplies.RequireOutsideRepository(Settings(repository + Path.DirectorySeparatorChar, output), set); return false; }
            catch (InvalidOperationException) { return true; }
            finally { Console.SetError(errors); }
        }
        foreach (var inside in new[] { repository, Path.Combine(repository, "out", "run"), repository.ToUpperInvariant() + "/out/", Path.Combine(folder, "out", "..", "repo", "out"), Path.Combine(other, "out") })
            Require(Stops(inside) && Stops(inside, "channel-support") && !Stops(inside, "home-existing"));
        Require(!Stops(Path.Combine(folder, "repo-runs", "run")) && !Stops(Path.Combine(folder, "run")));
        return Task.CompletedTask;
    });

    private static QualificationSettings Settings(string repository, string output) =>
        new("offline_run", repository, output, Secret, Secret, Secret) { RabbitMqConnectionString = "amqp://user:fictitious-secret@broker" };

    private static TurnMetadata Metadata() => new(1, 1, 500, null, null, true, null, new("connection", 1, "hash", "capabilities-v1", 1, "whatsapp-assistant"),
        [new(AgentOracle.Draft, 2, 500, "complete")]);

    private static JsonElement Read(string folder, string id)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, QualificationPrivateReplies.Folder, id + ".json")));
        return document.RootElement.Clone();
    }

    private static void WithFolder(Func<string, Task> check)
    {
        var folder = Directory.CreateTempSubdirectory("private-replies-").FullName;
        try { check(folder).GetAwaiter().GetResult(); }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static void Require(bool valid) { if (!valid) throw new InvalidOperationException("Offline private reply check failed."); }
}
