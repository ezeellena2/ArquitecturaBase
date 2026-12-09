using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

/// <summary>Reads the Manual catalog options needed to describe the detail of one response.</summary>
public interface IFormEntryManualCatalogReader
{
    Task<FormEntryManualCatalogBatchRow> FindAsync(IReadOnlyList<FormEntryManualOptionProbe> probes,
        IReadOnlyList<FormEntrySavedGroupProbe> saved, CancellationToken cancellationToken);
}
