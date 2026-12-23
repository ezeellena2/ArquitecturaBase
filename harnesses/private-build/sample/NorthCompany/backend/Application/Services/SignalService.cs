using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Lighthouse.Models;
using ArquitecturaBase.Domain.Modules.Lighthouse;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Services;

internal sealed class SignalService(ISignalReader signals) : ISignalService
{
    public async Task<Result<SignalResponse>> GetAsync(string code, CancellationToken cancellationToken) =>
        (await signals.ListAsync(cancellationToken)).FirstOrDefault(signal => signal.Code == code) is { } signal
            ? new SignalResponse(signal.Code, signal.Coast, signal.RangeKm)
            : SignalErrors.NotFound;
}
