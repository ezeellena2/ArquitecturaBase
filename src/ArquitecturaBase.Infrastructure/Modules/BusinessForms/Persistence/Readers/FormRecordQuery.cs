using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal static class FormRecordQuery
{
    internal static IQueryable<FormRecordLightRow> ByCompletedReceipt(ApplicationDbContext dbContext, IReadOnlyCollection<Guid> sourceReceiptIds) =>
        from receipt in dbContext.Set<BusinessFormCaptureReceipt>().AsNoTracking()
        where sourceReceiptIds.Contains(receipt.SourceReceiptId) && receipt.State == "Completed" && receipt.RecordId != null
        join record in dbContext.Set<BusinessFormRecord>().AsNoTracking() on receipt.RecordId equals (Guid?)record.Id
        join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on record.DefinitionId equals definition.Id
        select new FormRecordLightRow(receipt.SourceReceiptId, record.Id, record.Number, definition.Id, definition.Prefix,
            record.VersionId, record.ValuesJson);

    internal sealed record FormRecordLightRow(Guid SourceReceiptId, Guid RecordId, long Number, Guid DefinitionId,
        string Prefix, Guid VersionId, string ValuesJson)
    {
        internal FormRecordStoredRow WithCollections(FormResponseVersionRow version, IReadOnlyList<FormRecordReferenceRow> references,
            IReadOnlyList<FormRecordFileRow> files) => new(SourceReceiptId, RecordId, Number, DefinitionId, Prefix, version.Id,
                version.Number, version.NameJson, version.SchemaJson, ValuesJson, references, files);

        public override string ToString() => "FormRecordLightRow { Content = [REDACTED] }";
    }
}
