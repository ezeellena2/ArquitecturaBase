using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

/// <summary>How the fed catalogs stand, to know which ones are due. Only reads.</summary>
public interface IFormCatalogFeedReader
{
    Task<bool> ExistsDueAsync(
        IReadOnlyCollection<string> keys,
        DateTime nowUtc,
        DateTime retryCutoffUtc,
        DateTime refreshCutoffUtc,
        CancellationToken cancellationToken);

    Task<int> CountAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    Task<IReadOnlyList<FormCatalogFeedRow>> ListAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);
}
