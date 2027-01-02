using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableExternalDataCache : IExternalDataCache
{
    public Task<Result<ExternalDataSnapshot<T>>> ReadAsync<TReader, TState, T>(string connection, string name, TState state,
        Func<TReader, TState, CancellationToken, Task<Result<T>>> read, bool refresh, CancellationToken cancellationToken)
        where TReader : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<Result<ExternalDataSnapshot<T>>>(ExternalDataErrors.NotReady);
    }
}
