namespace ArquitecturaBase.ArchitectureTests.Support;

internal interface IModuleArchitectureContribution
{
    IReadOnlyCollection<string> LockOwners { get; }
    IReadOnlyCollection<string> LockPrefixes { get; }
    IReadOnlyCollection<string> BulkUpdateOwners { get; }
    IReadOnlyCollection<string> AdditionalUseCaseEntryPoints => [];

    /// <summary>
    /// Los tipos de Application del módulo que, sin abrir un límite propio, corren en orden más de uno ajeno: los coordinadores de
    /// pasos del ADR 0001 (enmienda del 2026-12-06). El aporte dice por qué cada uno.
    /// </summary>
    IReadOnlyCollection<string> StepCoordinators => [];
    IReadOnlyCollection<Type> CapabilityReadPorts => [];

    /// <summary>Lo que un lector del módulo devuelve sin el sufijo Row ni Response; el aporte dice por qué.</summary>
    IReadOnlyCollection<Type> ReaderOutputExceptions => [];
}

internal static class ModuleTestContributions
{
    public static IReadOnlyCollection<IModuleArchitectureContribution> All { get; } =
        [.. typeof(ModuleTestContributions).Assembly.GetTypes()
            .Where(x => x.IsClass && !x.IsAbstract && typeof(IModuleArchitectureContribution).IsAssignableFrom(x))
            .OrderBy(x => x.FullName, StringComparer.Ordinal)
            .Select(x => (IModuleArchitectureContribution)Activator.CreateInstance(x, nonPublic: true)!)];
}
