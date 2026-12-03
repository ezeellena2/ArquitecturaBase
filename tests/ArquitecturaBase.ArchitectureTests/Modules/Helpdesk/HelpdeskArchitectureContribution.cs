using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.Helpdesk;

internal sealed class HelpdeskArchitectureContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.HelpdeskAdvisoryLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["helpdesk:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];
}
