using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface ISqlMcpReader
{
    Task<SqlMcpPage?> ReadAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpQuery query,
        CancellationToken cancellationToken);
}
