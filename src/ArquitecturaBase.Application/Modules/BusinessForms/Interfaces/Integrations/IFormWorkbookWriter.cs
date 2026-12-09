using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
public interface IFormWorkbookWriter
{
    byte[] Write(FormWorkbookRequest request, CancellationToken cancellationToken);
    Task<Result<Stream>> WriteStreamAsync(FormWorkbookStreamSheet sheet, CancellationToken cancellationToken);
}
