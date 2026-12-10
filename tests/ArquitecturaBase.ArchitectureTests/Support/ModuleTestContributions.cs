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

    /// <summary>Puertos excepcionales ligados a una fuente externa concreta y a su caso de revisión (ADR 0042).</summary>
    IReadOnlyCollection<ExternalCapabilityBoundary> ExternalCapabilityBoundaries => [];

    /// <summary>Lo que un lector del módulo devuelve sin el sufijo Row ni Response; el aporte dice por qué.</summary>
    IReadOnlyCollection<Type> ReaderOutputExceptions => [];

    /// <summary>
    /// Los BackgroundService del módulo que quedan vivos leyendo un Channel en memoria sin sondear PostgreSQL (ADR 0039, MW7).
    /// Clave: FullName del tipo; valor: motivo explícito.
    /// </summary>
    IReadOnlyDictionary<string, string> InMemoryChannelWorkers => new Dictionary<string, string>();

    /// <summary>
    /// Los tipos de Application del módulo que llaman a Task.Delay sólo dentro de un pedido HTTP activo y nunca en reposo (MW7, H14).
    /// Clave: FullName del tipo; valor: motivo explícito.
    /// </summary>
    IReadOnlyDictionary<string, string> RequestBoundWaitServices => new Dictionary<string, string>();

    /// <summary>
    /// Los IHostedService directos del módulo (sin BackgroundService ni sufijo *Startup) que ejecutan una sola comprobación o aviso
    /// al arrancar y nunca dejan trabajo corriendo en segundo plano (ADR 0039, MW7). Clave: FullName del tipo; valor: motivo explícito.
    /// </summary>
    IReadOnlyDictionary<string, string> OneShotStartupHostedServices => new Dictionary<string, string>();

    /// <summary>
    /// Los tipos técnicos no-IHostedService del módulo (Infrastructure/Api) con una espera acotada dentro de una operación activa o
    /// durante el drenaje de apagado, nunca un bucle de sondeo en reposo (MW7). Clave: FullName del tipo; valor: motivo explícito.
    /// </summary>
    IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes => new Dictionary<string, string>();
}

internal sealed record ExternalCapabilityBoundary(string Source, IReadOnlyCollection<Type> Ports, Type ReviewPort);

internal static class ModuleTestContributions
{
    public static IReadOnlyCollection<IModuleArchitectureContribution> All { get; } =
        [.. typeof(ModuleTestContributions).Assembly.GetTypes()
            .Where(x => x.IsClass && !x.IsAbstract && typeof(IModuleArchitectureContribution).IsAssignableFrom(x))
            .OrderBy(x => x.FullName, StringComparer.Ordinal)
            .Select(x => (IModuleArchitectureContribution)Activator.CreateInstance(x, nonPublic: true)!)];
}
