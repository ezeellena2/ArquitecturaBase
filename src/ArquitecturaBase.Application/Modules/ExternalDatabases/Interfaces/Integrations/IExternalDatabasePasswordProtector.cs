using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface IExternalDatabasePasswordProtector
{
    ExternalDatabasePassword Protect(Guid id, string password);
}
