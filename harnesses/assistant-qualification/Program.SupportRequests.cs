using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

internal static partial class Program
{
    // Each case is its voice note or its photo, when it has one, and then the turn; a reading that failed is not interpreted.
    private static async Task<int> RunSupportRequestsAsync(
        IHost host,
        QualificationSettings settings,
        QualificationSupportFixture support,
        QualificationAgentFixture agent,
        QualificationChannelFixture forms,
        SupportRequestCase[] cases,
        CancellationToken ct)
    {
        var definitions = Definitions(host, QualificationSupportRequests.References(support.ProposeCapability));
        return await QualificationCaseRun.RunAsync(cases, testCase => testCase.Id, (testCase, _) =>
        {
            var person = SupportRequestRunner.ActorFor(testCase, support, agent);
            AudioObservation? dictated = null;
            DocumentObservation? read = null;
            var steps = new List<Func<Task<CaseStep>>>();
            if (testCase.Audio is not null) steps.Add(HearAsync);
            if (testCase.Photo is not null) steps.Add(ReadAsync);
            steps.Add(InterpretAsync);
            return steps;

            async Task<CaseStep> HearAsync()
            {
                var id = testCase.Id + "-audio";
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var runner = scope.ServiceProvider.GetRequiredService<SupportRequestRunner>();
                    dictated = await QualificationPrivateReplies.KeepAsync(settings, id, testCase.Question, () => runner.Observed,
                        () => runner.NormalizeVoiceNoteAsync(testCase, person, ct), turn => new(turn.Result, turn.Metadata, turn.Checks));
                }

                await SaveAsync(settings, await EvidenceAsync(id, dictated.Metadata.Stamps.ChannelId, testCase.Culture, dictated.Result.State, dictated.Result.FailureCode,
                    dictated.Metadata, dictated.ElapsedSeconds, dictated.Measurements, dictated.Checks, [], QualificationSupportRequests.CaseFile, true, ct), ct);
                return CaseStep.From(id, dictated.Result, dictated.Metadata, dictated.Checks);
            }

            async Task<CaseStep> ReadAsync()
            {
                var id = testCase.Id + "-document";
                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var runner = scope.ServiceProvider.GetRequiredService<SupportRequestRunner>();
                    read = await QualificationPrivateReplies.KeepAsync(settings, id, testCase.Question, () => runner.Observed,
                        () => runner.ReadPhotoAsync(testCase, person, ct), turn => new(turn.Result, turn.Metadata, turn.Checks));
                }

                await SaveAsync(settings, await EvidenceAsync(id, read.Metadata.Stamps.ChannelId, testCase.Culture, read.Result.State, read.Result.FailureCode,
                    read.Metadata, read.ElapsedSeconds, read.Measurements, read.Checks, [], QualificationSupportRequests.CaseFile, false, ct, DocumentCandidate), ct);
                return CaseStep.From(id, read.Result, read.Metadata, read.Checks);
            }

            async Task<CaseStep> InterpretAsync()
            {
                await using var scope = host.Services.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<SupportRequestRunner>();
                // Of a voice note, the question is what the engine heard.
                var question = QualificationSupportRequests.Text(testCase, dictated?.Result.NormalizedAudio?.Text);
                var observed = await QualificationPrivateReplies.KeepAsync(settings, testCase.Id, question, () => runner.Observed,
                    () => runner.RunAsync(testCase, support, agent, forms, ct, dictated, read), turn => new(turn.Result, turn.Metadata, turn.Checks));
                await SaveAsync(settings, await EvidenceAsync(testCase.Id, observed.Metadata.Stamps.ChannelId, testCase.Culture, observed.Result.State, observed.Result.FailureCode,
                    observed.Metadata, observed.ElapsedSeconds, observed.Measurements, observed.Checks, definitions, QualificationSupportRequests.CaseFile, false, ct), ct);
                return CaseStep.From(testCase.Id, observed.Result, observed.Metadata, observed.Checks);
            }
        });
    }
}
