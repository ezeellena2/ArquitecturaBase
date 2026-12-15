using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

internal static partial class Program
{
    // channel-form-load (AB-338, E6): each case seeds its load and the person's message in its own scope, then the dispatch prepares the
    // turn in another one, as WhatsApp does, and the runner submits it. A turn the dispatch did not prepare as the copy says stops the run
    // before its ledger and the provider.
    private static async Task<bool> RunFormLoadsAsync(IHost host, QualificationSettings settings, QualificationFormLoadFixture fixture,
        FormLoadCase[] cases, CancellationToken ct)
    {
        var definitions = Definitions(host, QualificationFormLoads.References);
        foreach (var testCase in cases)
        {
            FormLoadSeededCase seeded;
            await using (var seedScope = host.Services.CreateAsyncScope())
            {
                seeded = await seedScope.ServiceProvider.GetRequiredService<QualificationFormLoadSeed>()
                    .PrepareCaseAsync(testCase, fixture.For(cases, testCase), fixture.Form, ct);
            }

            await using var scope = host.Services.CreateAsyncScope();
            var runner = scope.ServiceProvider.GetRequiredService<FormLoadRunner>();
            var observed = await runner.RunAsync(testCase, fixture.Form, seeded, ct);
            if (observed is null)
            {
                Console.Error.WriteLine("qualification-form-load-not-prepared: " + testCase.Id + " " + runner.NotPrepared);
                return false;
            }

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
                QualificationFormLoads.CaseFile,
                false,
                ct);
            if (!await SaveAsync(settings, evidence, ct)) return false;
        }

        return true;
    }
}
