using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormRecordReader(ApplicationDbContext dbContext) : IFormRecordReader
{
    public async Task<IReadOnlyDictionary<Guid, string>> ListAmendmentsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormRecord>().AsNoTracking()
            .Where(record => sourceReceiptIds.Contains(record.SourceReceiptId) && (record.ReplacedByRecordId != null || record.State == FormRecordState.Voided))
            .ToDictionaryAsync(record => record.SourceReceiptId, record => record.ReplacedByRecordId != null ? "Replaced" : "Voided", cancellationToken);
    public async Task<FormRecordReadBatch> FindBatchAsync(IReadOnlyCollection<Guid> sourceReceiptIds, IReadOnlyDictionary<Guid, FormResponseVersionRow>? versions, CancellationToken cancellationToken)
    {
        if (sourceReceiptIds.Count == 0) return new([], versions ?? new Dictionary<Guid, FormResponseVersionRow>());
        var rows = await FormRecordQuery.ByCompletedReceipt(dbContext)
            .Where(record => sourceReceiptIds.Contains(record.SourceReceiptId)).ToListAsync(cancellationToken);
        if(rows.Count==0)return new([], versions ?? new Dictionary<Guid, FormResponseVersionRow>());
        if(versions is null)
        {
            var versionIds=rows.Select(row=>row.VersionId).Distinct().ToArray();
            versions=await ListVersionsAsync(versionIds,cancellationToken);
        }
        var ids = rows.Select(row => row.RecordId).ToArray();
        var references = await FormRecordQuery.References(dbContext, ids).ToListAsync(cancellationToken);
        var byRecord = references.ToLookup(reference => reference.RecordId);
        var files = await FormRecordQuery.Files(dbContext, ids).ToListAsync(cancellationToken);
        var filesByRecord = files.ToLookup(file => file.RecordId);
        return new(rows.Select(row => row.WithCollections(versions[row.VersionId], byRecord[row.RecordId].ToArray(),
            filesByRecord[row.RecordId].ToArray())).ToArray(), versions);
    }
}
