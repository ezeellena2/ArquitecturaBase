using System.Data;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

/// <summary>Runs the query of a module over a connection already verified. The errors are the ones of ExternalDataErrors.</summary>
public interface IExternalDataSession
{
    Task<Result<IReadOnlyList<T>>> ListAsync<T>(ExternalDatabaseTestRow connection, ExternalDataQuery query, Func<IDataRecord, T> map,
        CancellationToken cancellationToken);
}
