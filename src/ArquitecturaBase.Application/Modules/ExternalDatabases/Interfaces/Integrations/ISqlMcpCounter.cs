using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface ISqlMcpCounter
{
    Task<long?> CountAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpCountRequest request,
        CancellationToken cancellationToken);
}
