using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

internal static partial class Program
{
    private static async Task<bool> RunSupportRequestsAsync(
        IHost host,
        QualificationSettings settings,
        QualificationSupportFixture support,
        QualificationAgentFixture agent,
        QualificationChannelFixture forms,
        SupportRequestCase[] cases,
        CancellationToken ct)
    {
        var definitions = Definitions(host, QualificationSupportRequests.References(support.ProposeCapability));
        foreach (var testCase in cases)
        {
            var person = SupportRequestRunner.ActorFor(testCase, support, agent);

            AudioObservation? dictated = null;
            if (testCase.Audio is not null)
            {
                await using (var audioScope = host.Services.CreateAsyncScope())
                {
                    dictated = await audioScope.ServiceProvider.GetRequiredService<SupportRequestRunner>()
                        .NormalizeVoiceNoteAsync(testCase, person, ct);
                }

                var heard = await EvidenceAsync(
                    testCase.Id + "-audio",
                    dictated.Metadata.Stamps.ChannelId,
                    testCase.Culture,
                    dictated.Result.State,
                    dictated.Result.FailureCode,
                    dictated.Metadata,
                    dictated.ElapsedSeconds,
                    dictated.Measurements,
                    dictated.Checks,
                    [],
                    QualificationSupportRequests.CaseFile,
                    true,
                    ct);
                if (!await SaveAsync(settings, heard, ct)) return false;
            }

            DocumentObservation? read = null;
            if (testCase.Photo is not null)
            {
                await using (var photoScope = host.Services.CreateAsyncScope())
                {
                    read = await photoScope.ServiceProvider.GetRequiredService<SupportRequestRunner>()
                        .ReadPhotoAsync(testCase, person, ct);
                }

                var reading = await EvidenceAsync(
                    testCase.Id + "-document",
                    read.Metadata.Stamps.ChannelId,
                    testCase.Culture,
                    read.Result.State,
                    read.Result.FailureCode,
                    read.Metadata,
                    read.ElapsedSeconds,
                    read.Measurements,
                    read.Checks,
                    [],
                    QualificationSupportRequests.CaseFile,
                    false,
                    ct,
                    DocumentCandidate);
                if (!await SaveAsync(settings, reading, ct)) return false;
            }

            await using var scope = host.Services.CreateAsyncScope();
            var observed = await scope.ServiceProvider.GetRequiredService<SupportRequestRunner>()
                .RunAsync(testCase, support, agent, forms, ct, dictated, read);
            var evidence = await EvidenceAsync(
                testCase.Id,
                observed.Metadata.Stamps.ChannelId,
                testCase.Culture,
                observed.Result.State,
                observed.Result.FailureCode,
                observed.Metadata,
                observed.ElapsedSeconds,
                observed.Measurements,
                observed.Checks,
                definitions,
                QualificationSupportRequests.CaseFile,
                false,
                ct);
            if (!await SaveAsync(settings, evidence, ct)) return false;
        }

        return true;
    }
}
