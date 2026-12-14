using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.Arca;

internal sealed class ArcaTransactionContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.Arca.Persistence.ArcaLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["arca-connection:", "arca-ticket:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    // R8 (ResourceLockKeyTests).
    public IReadOnlyDictionary<string, string> GlobalLocks { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["arca-connection:installation"] = "Toda escritura de ARCA toma la conexión de la instalación, también las de las familias (ArcaLockKeys).",
    };

    public IReadOnlyCollection<string> GlobalLockUseCases { get; } =
    [
        .. GlobalLockUse.Of("arca-connection:installation", "ArquitecturaBase.Application.Modules.Arca.Channels.Invoicing.",
            "ArcaStructuredRecordIssuer.CancelAsync", "ArcaStructuredRecordIssuer.EnqueueAsync", "ArcaStructuredRecordIssuer.EnqueueReversalAsync",
            "ArcaStructuredRecordIssuer.ReviewAsync"),
    ];

    // Coordinadores de pasos (ADR 0001, enmienda del 2026-12-06), sin límite propio:
    // - El robot reserva la empresa y, si su cola está llena, cierra enseguida la corrida (IArcaRobotRunStore, un límite por paso).
    // - La constancia pide el ticket compartido (que el proveedor guarda en sus pasos), consulta el padrón fuera de toda transacción y
    //   después guarda la empresa.
    // - La ronda de comprobantes de Wolverine (MW5) drena las secuencias listas y sus PDFs enseguida después del CAE, cada paso en su scope.
    public IReadOnlyCollection<string> StepCoordinators =>
    [
        "ArquitecturaBase.Application.Modules.Arca.Services.Connection.ArcaRobotService",
        "ArquitecturaBase.Application.Modules.Arca.Channels.Registry.ArcaRegistryServiceDefinition",
        "ArquitecturaBase.Application.Modules.Arca.Services.Invoicing.ArcaVoucherRoundService",
    ];

    public IReadOnlyDictionary<string, string> InMemoryChannelWorkers { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Robot.ArcaCompanyRobotBackgroundService"] =
                "Worker #18 (ADR 0026 y ADR 0039): lee el Channel en memoria del lado de la empresa, que lleva la clave fiscal sólo en RAM.",
        };

    public IReadOnlyDictionary<string, string> OneShotStartupHostedServices { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Robot.ArcaRobotBrowserCheck"] =
                "Comprobación única al arrancar del navegador Playwright del robot de delegación, sin bucle ni temporizador.",
            ["ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing.ArcaInvoicingStorageCheck"] =
                "Comprobación única al arrancar del almacén privado de comprobantes fiscales, sin bucle ni temporizador.",
        };

    public IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.Arca.Connection.ArcaAccessTicketProvider"] =
                "Espera corta acotada dentro de un pedido activo mientras otra petición concurrente renueva el ticket WSAA compartido.",
            ["ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Robot.PlaywrightArcaDelegationRobot"] =
                "Latido de renovación del lease con PeriodicTimer sólo durante una corrida activa de Playwright, nunca en reposo.",
        };
}
