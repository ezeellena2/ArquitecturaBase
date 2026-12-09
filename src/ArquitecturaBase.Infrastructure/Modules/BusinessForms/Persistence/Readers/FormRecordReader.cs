using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Files;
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
        var references = await dbContext.Set<BusinessFormRecordReference>().AsNoTracking()
            .Where(reference => ids.Contains(reference.RecordId))
            .Select(reference => new FormRecordReferenceRow(reference.RecordId, reference.FieldId, reference.CatalogId,
                reference.CatalogRevision, reference.ItemId, reference.Text, reference.Detail, reference.CatalogName, reference.TranslationsJson, reference.Value, reference.ValueType, reference.FieldValuesJson, reference.Row))
            .ToListAsync(cancellationToken);
        var byRecord = references.ToLookup(reference => reference.RecordId);
        var files = await (from reference in dbContext.Set<BusinessFormRecordFile>().AsNoTracking()
            where ids.Contains(reference.RecordId)
            join file in dbContext.Set<StoredFile>().AsNoTracking() on reference.FileId equals file.Id
            select new FormRecordFileRow(reference.RecordId, reference.FieldId, file.Id, reference.Position,
                file.Name, file.ContentType, file.Size, file.ThumbnailKey != null)).ToListAsync(cancellationToken);
        var filesByRecord = files.ToLookup(file => file.RecordId);
        return new(rows.Select(row => row.WithCollections(versions[row.VersionId], byRecord[row.RecordId].ToArray(),
            filesByRecord[row.RecordId].ToArray())).ToArray(), versions);
    }
}
