using ArquitecturaBase.Application.Modules.Lighthouse.Models;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;

public interface ISignalReader
{
    Task<IReadOnlyList<SignalRow>> ListAsync(CancellationToken cancellationToken);
}
