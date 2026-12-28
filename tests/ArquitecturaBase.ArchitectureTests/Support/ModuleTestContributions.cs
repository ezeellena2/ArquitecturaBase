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

    /// <summary>Dependencias prestadas por una propiedad, con su motivo y fecha de retiro en el aporte del módulo.</summary>
    IReadOnlyCollection<(string Owner, string Property, Type Dependency)> ExposedDependencies => [];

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

    /// <summary>R8: las claves de lock del módulo sin recurso, con el motivo de que sean de todo el sistema (<c>ResourceLockKeyTests</c>).</summary>
    IReadOnlyDictionary<string, string> GlobalLocks => new Dictionary<string, string>();

    /// <summary>
    /// R8: los casos de uso del módulo que alcanzan una clave sin recurso, de cualquier módulo, como «clave ← Tipo.Método»
    /// (<see cref="GlobalLockUse.Of"/>): cambian lo que esa clave protege.
    /// </summary>
    IReadOnlyCollection<string> GlobalLockUseCases => [];

    /// <summary>R8: los que la alcanzan sin cambiar lo que protege, con su ticket: salen de la lista al arreglarse.</summary>
    IReadOnlyDictionary<string, string> GlobalLockDebt => new Dictionary<string, string>();

    /// <summary>
    /// R3: los lectores o repositorios del módulo cuyo SQL recorre JSON con un camino recursivo o compara con expresiones
    /// regulares, con su ticket (<c>BoundedReaderQueryTests</c>): salen de la lista al arreglarse.
    /// </summary>
    IReadOnlyDictionary<string, string> UnboundedSqlReaders => new Dictionary<string, string>();

    /// <summary>
    /// R3: los casos de uso del módulo que alcanzan un <c>ListAll*</c>, que trae una tabla entera (<c>BoundedReaderQueryTests</c>).
    /// Clave: FullName del tipo y método; valor: por qué necesita todas las filas.
    /// </summary>
    IReadOnlyDictionary<string, string> FullLoadUseCases => new Dictionary<string, string>();

    /// <summary>
    /// N2: los PUT o PATCH del módulo cuyo cuerpo no lleva <c>ExpectedRevision</c> (<c>RevisionContractTests</c>). Clave:
    /// «Controller.Acción»; valor: qué compara en su lugar o por qué no pisa a nadie.
    /// </summary>
    IReadOnlyDictionary<string, string> WritesWithoutRevision => new Dictionary<string, string>();
}

/// <summary>Las entradas «clave ← Tipo.Método» de <see cref="IModuleArchitectureContribution.GlobalLockUseCases"/>.</summary>
internal static class GlobalLockUse
{
    public static IEnumerable<string> Of(string key, string typePrefix, params string[] methods) =>
        methods.Select(method => $"{key} ← {typePrefix}{method}");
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
