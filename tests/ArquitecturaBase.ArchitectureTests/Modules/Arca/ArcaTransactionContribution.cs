using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.Arca;

internal sealed class ArcaTransactionContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.Arca.Persistence.ArcaLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["arca-connection:", "arca-ticket:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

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
}
