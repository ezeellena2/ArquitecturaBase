using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.Helpdesk;

internal sealed class HelpdeskArchitectureContribution : IModuleArchitectureContribution
{
    // helpdesk.classify@1 sólo lee las opciones guardadas con el pedido.
    public IReadOnlyCollection<Type> CapabilityReadPorts => [typeof(IHelpdeskClassificationReader)];
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.HelpdeskAdvisoryLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["helpdesk:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    // Coordinadores de pasos (ADR 0001, enmienda del 2026-12-06), sin límite propio: «Actualizar» reserva la consulta, pregunta a Jira y
    // guarda o anota la falla con HelpdeskSyncSteps; la clasificación guarda con HelpdeskClassificationSteps antes y después de la IA; y la
    // ronda de Wolverine (MW5) despacha primero el pedido recién clasificado y después el resto vencido, cada paso en su scope.
    public IReadOnlyCollection<string> StepCoordinators =>
    [
        "ArquitecturaBase.Application.Modules.Helpdesk.Services.HelpdeskSyncService",
        "ArquitecturaBase.Application.Modules.Helpdesk.Services.HelpdeskClassificationService",
        "ArquitecturaBase.Application.Modules.Helpdesk.Services.HelpdeskDispatchRoundService",
    ];

    public IReadOnlyDictionary<string, string> InMemoryChannelWorkers { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.Helpdesk.HelpdeskFailureBackgroundService"] =
                "Worker #15 (ADR 0039): vacía el Channel acotado en memoria de fallas de log sin sondear la base en reposo.",
        };

    public IReadOnlyDictionary<string, string> RequestBoundWaitServices { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Application.Modules.Helpdesk.Services.HelpdeskRequestService"] =
                "WaitForTicketAsync espera hasta 5 s dentro del POST activo del alta y nunca corre en reposo (ADR 0039, H14).",
        };
}
