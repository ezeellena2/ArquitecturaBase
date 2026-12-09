using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal sealed partial class FormResponseReader
{
    public async Task<IReadOnlyList<FormResponseStoredRow>> ListExportBatchAsync(FormResponseDefinitionRow definition, IReadOnlyCollection<Guid> ids,
        IReadOnlyCollection<Guid> attachmentFields, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<BusinessFormRecord>().AsNoTracking()
            .Where(record => record.DefinitionId == definition.Id && ids.Contains(record.SourceReceiptId))
            .Select(record => new
            {
                record.Id, record.SourceReceiptId, record.Number, record.VersionId, record.ValuesJson,
                record.SubmittedAtUtc, record.CreatedAtUtc, record.ActorUserId, record.State, record.OriginalReceiptId,
                DisplayName = dbContext.Users.Where(user => user.Id == record.ActorUserId).Select(user => user.DisplayName).FirstOrDefault(),
            }).ToArrayAsync(cancellationToken);
        var recordIds = rows.Select(row => row.Id).ToArray();
        var references = (await FormRecordQuery.References(dbContext, recordIds).ToArrayAsync(cancellationToken)).ToLookup(reference => reference.RecordId);
        // Published workbooks show the names in attachment columns. Older responses store those names in StoredFiles.
        var files = attachmentFields.Count == 0 ? [] :
            await FormRecordQuery.Files(dbContext, recordIds, attachmentFields).ToArrayAsync(cancellationToken);
        var byRecord = files.ToLookup(file => file.RecordId);
        return rows.Select(row =>
        {
            var version = definition.VersionsById[row.VersionId];
            var record = new FormRecordStoredRow(row.SourceReceiptId, row.Id, row.Number, definition.Id, definition.Prefix, version.Id,
                version.Number, version.NameJson, version.SchemaJson, row.ValuesJson, references[row.Id].ToArray(), byRecord[row.Id].ToArray());
            return new FormResponseStoredRow(record, row.SubmittedAtUtc, new(row.ActorUserId, row.DisplayName),
                row.CreatedAtUtc, row.State.ToString()) { OriginalReceiptId = row.OriginalReceiptId, Version = version };
        }).ToArray();
    }
}
