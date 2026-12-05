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
}
