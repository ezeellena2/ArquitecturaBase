namespace ArquitecturaBase.Application.Modules.Lighthouse.Interfaces.Services;

public interface ISignalReviewService
{
    Task ReviewAsync(CancellationToken cancellationToken);
}
