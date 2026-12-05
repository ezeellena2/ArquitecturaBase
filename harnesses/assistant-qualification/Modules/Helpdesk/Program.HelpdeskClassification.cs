using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

internal static partial class Program
{
    // Soporte, phase 5: helpdesk.classify@1 on its own run and database, with the base seed and two requesters of its own.
    static partial void AddModuleSets(List<QualificationModuleSet> sets) => sets.Add(new(
        HelpdeskClassificationCases.CaseSetName,
        async ct => [.. (await HelpdeskClassificationCases.LoadVerifiedAsync(ct)).Select(testCase => testCase.Id)],
        RunHelpdeskClassificationAsync,
        HelpdeskClassificationCases.Resume,
        HelpdeskClassificationOfflineChecks.All));

    // Each case in the fixture's order, alternating between the requesters; it stops at the first failed check.
    private static async Task<bool> RunHelpdeskClassificationAsync(IHost host, QualificationSettings settings, CancellationToken ct)
    {
        var cases = await HelpdeskClassificationCases.LoadVerifiedAsync(ct);
        var definitions = Definitions(host, [HelpdeskClassificationCases.Classify]);
        var requesters = await HelpdeskClassificationRunner.SeedAsync(host.Services, ct);
        for (var index = 0; index < cases.Length; index++)
        {
            var testCase = cases[index];
            var observed = await HelpdeskClassificationRunner.RunAsync(host.Services, testCase, requesters[HelpdeskClassificationCases.Requester(index)], ct);
            var evidence = await EvidenceAsync(testCase.Id, HelpdeskClassificationCases.ChannelId, HelpdeskClassificationCases.Culture,
                observed.Result.State, observed.Result.FailureCode, observed.Metadata, observed.ElapsedSeconds, observed.Measurements,
                observed.Checks, definitions, HelpdeskClassificationCases.CaseFile, false, ct);
            if (!await SaveAsync(settings, evidence, ct)) return false;
        }

        return true;
    }
}
