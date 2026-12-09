using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormRecordReader
{
    public async Task<IReadOnlyDictionary<Guid, FormResponseVersionRow>> ListVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken ct)
    {
        if (versionIds.Count == 0) return new Dictionary<Guid, FormResponseVersionRow>();
        var rows = await FormRecordQuery.WithPublication(dbContext)
            .Where(version => versionIds.Contains(version.Id)).ToArrayAsync(ct);
        var versions = rows.Select(row => row.ToVersion()).ToDictionary(version => version.Id);
        if (versions.Count != versionIds.Distinct().Count())
            throw new InvalidOperationException("The sealed form publication presentation is missing.");
        return versions;
    }

}
