using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Lighthouse.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Lighthouse.Persistence.Readers;

internal sealed class SignalReader : ISignalReader
{
    private static readonly SignalRow[] Signals = [new("L-1", "Este", 40), new("L-2", "Este", 25), new("L-3", "Oeste", 60)];

    public Task<IReadOnlyList<SignalRow>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SignalRow>>(Signals);
}
