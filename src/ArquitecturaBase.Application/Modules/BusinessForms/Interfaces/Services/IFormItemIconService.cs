using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

/// <summary>The emoji of a form or a catalog (IW1-B). It applies as soon as it is saved, without publishing.</summary>
public interface IFormItemIconService
{
    Task<Result<FormItemIconResponse>> SetAsync(FormFolderItemKind kind, Guid itemId, SetFormItemIconRequest request, CancellationToken cancellationToken);
}
