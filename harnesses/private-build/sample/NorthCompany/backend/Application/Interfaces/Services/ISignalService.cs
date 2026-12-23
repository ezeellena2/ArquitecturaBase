using ArquitecturaBase.Application.Modules.Lighthouse.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;

public interface ISignalService
{
    Task<Result<SignalResponse>> GetAsync(string code, CancellationToken cancellationToken);
}
