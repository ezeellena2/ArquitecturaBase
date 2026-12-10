using ArquitecturaBase.Application.Models.Assistant;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

// A qualification set an optional module brings in its own folder (Modules/<Module>): the core names neither the module nor its types,
// so removing the folder removes the set. Its name; its case ids, read and verified from its public fixture without secrets, DI, a
// database or the provider (--list, and before a live run's ledger or database); the live run after the host starts, which seeds what
// it needs and stops at the first failed check; the context a ledger of its own resumes with (null for any other ledger, an exception
// for one of its own with another scope); and its offline checks.
internal sealed record QualificationModuleSet(
    string Name,
    Func<CancellationToken, Task<IReadOnlyList<string>>> ListAsync,
    Func<IHost, QualificationSettings, CancellationToken, Task<bool>> RunAsync,
    Func<QualificationLedgerEntry, AssistantChannelContext?> Resume,
    IReadOnlyList<Action> OfflineChecks)
{
    public Func<CancellationToken, Task<bool>>? RunMockAsync { get; init; }
}

internal static partial class Program
{
    static partial void AddModuleSets(List<QualificationModuleSet> sets);
    static partial void AddExternalReadSets(List<QualificationModuleSet> sets);

    internal static IReadOnlyList<QualificationModuleSet> ModuleSets()
    {
        var sets = new List<QualificationModuleSet>();
        AddModuleSets(sets);
        AddExternalReadSets(sets);
        return sets;
    }
}
