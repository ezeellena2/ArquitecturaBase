using System.Data;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableExternalDataReader : IExternalDataReader
{
    public Task<Result<IReadOnlyList<T>>> ListAsync<T>(string connection, ExternalDataQuery query, Func<IDataRecord, T> map, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Result<IReadOnlyList<T>>>(ExternalDataErrors.NotReady);
    }
}
