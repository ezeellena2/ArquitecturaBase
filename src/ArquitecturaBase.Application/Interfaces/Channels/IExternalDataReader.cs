using System.Data;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Another database of the installation, read by a module with a query of its own (ADR 0041). The module that has the connections puts
/// the credential, the proof that the account only reads and the time limit. It returns every row or an error, never a part.
/// </summary>
public interface IExternalDataReader
{
    /// <param name="connection">The code that the administrator gave to the connection.</param>
    /// <param name="query">What to read.</param>
    /// <param name="map">Makes a row of the module out of each record, which is valid only during the call.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<Result<IReadOnlyList<T>>> ListAsync<T>(string connection, ExternalDataQuery query, Func<IDataRecord, T> map, CancellationToken cancellationToken);
}
