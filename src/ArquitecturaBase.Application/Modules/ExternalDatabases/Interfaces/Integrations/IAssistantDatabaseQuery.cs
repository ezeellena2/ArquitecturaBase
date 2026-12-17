using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface IAssistantDatabaseQuery
{
    Task<Result<AssistantQueryResult>> ReadAsync(ExternalDatabaseTestRow snapshot, AssistantQuery query, CancellationToken cancellationToken);
}
