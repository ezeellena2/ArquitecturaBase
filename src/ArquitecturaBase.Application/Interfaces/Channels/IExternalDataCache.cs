using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// What a module read from another database, kept for five minutes for everyone who asks for the same (ADR 0041): changing tab, filter or
/// page does not read it again. An error is not kept. Who may see it is checked before, in every request: this does not know who asks.
/// </summary>
public interface IExternalDataCache
{
    /// <param name="connection">The code that the administrator gave to the connection. Paused, tested or saved again, what was kept is not used.</param>
    /// <param name="name">What it is, with every value that changes the result and the version of its shape: «stock:20242025:v1».</param>
    /// <param name="state">What <paramref name="read"/> needs, without services of the request.</param>
    /// <param name="read">Reads it, with a <typeparamref name="TReader"/> of its own scope. <typeparamref name="T"/> goes and comes back as JSON.</param>
    /// <param name="refresh">Reads it again even if it was kept, and keeps the new one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<Result<ExternalDataSnapshot<T>>> ReadAsync<TReader, TState, T>(string connection, string name, TState state,
        Func<TReader, TState, CancellationToken, Task<Result<T>>> read, bool refresh, CancellationToken cancellationToken)
        where TReader : notnull;
}
