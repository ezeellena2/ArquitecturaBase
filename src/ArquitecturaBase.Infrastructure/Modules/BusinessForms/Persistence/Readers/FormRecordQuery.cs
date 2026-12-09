using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

internal static class FormRecordQuery
{
    internal static IQueryable<FormRecordReferenceRow> References(ApplicationDbContext dbContext, IReadOnlyCollection<Guid> recordIds) =>
        dbContext.Set<BusinessFormRecordReference>().AsNoTracking().Where(reference => recordIds.Contains(reference.RecordId))
            .Select(reference => new FormRecordReferenceRow(reference.RecordId, reference.FieldId, reference.CatalogId,
                reference.CatalogRevision, reference.ItemId, reference.Text, reference.Detail, reference.CatalogName, reference.TranslationsJson,
                reference.Value, reference.ValueType, reference.FieldValuesJson, reference.Row));

    internal static IQueryable<FormRecordFileRow> Files(ApplicationDbContext dbContext, IReadOnlyCollection<Guid> recordIds,
        IReadOnlyCollection<Guid>? fields = null) =>
        from reference in dbContext.Set<BusinessFormRecordFile>().AsNoTracking()
        where recordIds.Contains(reference.RecordId) && (fields == null || fields.Contains(reference.FieldId))
        join file in dbContext.Set<StoredFile>().AsNoTracking() on reference.FileId equals file.Id
        select new FormRecordFileRow(reference.RecordId, reference.FieldId, file.Id, reference.Position,
            file.Name, file.ContentType, file.Size, file.ThumbnailKey != null);

    internal static IQueryable<FormRecordLightRow> ByCompletedReceipt(ApplicationDbContext dbContext) =>
        from receipt in dbContext.Set<BusinessFormCaptureReceipt>().AsNoTracking()
        where receipt.State == "Completed" && receipt.RecordId != null
        join record in dbContext.Set<BusinessFormRecord>().AsNoTracking() on receipt.RecordId equals (Guid?)record.Id
        join definition in dbContext.Set<BusinessFormDefinition>().AsNoTracking() on record.DefinitionId equals definition.Id
        select new FormRecordLightRow
        {
            SourceReceiptId = receipt.SourceReceiptId,
            RecordId = record.Id,
            Number = record.Number,
            DefinitionId = definition.Id,
            Prefix = definition.Prefix,
            VersionId = record.VersionId,
            ValuesJson = record.ValuesJson,
        };

    internal static IQueryable<FormVersionPresentationRow> WithPublication(ApplicationDbContext dbContext) =>
        from version in dbContext.Set<BusinessFormVersion>().AsNoTracking()
        join operation in dbContext.Set<BusinessFormPublicationOperation>().AsNoTracking() on version.Id equals operation.VersionId
        where operation.DefinitionId == version.DefinitionId
        select new FormVersionPresentationRow
        {
            Id = version.Id,
            Number = version.Number,
            NameJson = version.NameJson,
            SchemaJson = version.SchemaJson,
            Culture = version.Culture,
            PublishedCultures = version.PublishedCultures,
        };

    internal sealed class FormRecordLightRow
    {
        public Guid SourceReceiptId { get; init; }
        public Guid RecordId { get; init; }
        public long Number { get; init; }
        public Guid DefinitionId { get; init; }
        public string Prefix { get; init; } = "";
        public Guid VersionId { get; init; }
        public string ValuesJson { get; init; } = "[]";

        internal FormRecordStoredRow WithCollections(FormResponseVersionRow version, IReadOnlyList<FormRecordReferenceRow> references,
            IReadOnlyList<FormRecordFileRow> files) => new(SourceReceiptId, RecordId, Number, DefinitionId, Prefix, version.Id,
                version.Number, version.NameJson, version.SchemaJson, ValuesJson, references, files);

        public override string ToString() => "FormRecordLightRow { Content = [REDACTED] }";
    }

    internal sealed class FormVersionPresentationRow
    {
        public Guid Id { get; init; }
        public long Number { get; init; }
        public string? NameJson { get; init; }
        public string? SchemaJson { get; init; }
        public string? Culture { get; init; }
        public string[]? PublishedCultures { get; init; }

        internal FormResponseVersionRow ToVersion()
        {
            // The version sealed its languages. Reading them does not open the protected manifest (F27).
            var cultures = PublishedCultures ?? [];
            if (Culture is not ("es" or "en") || !cultures.Contains(Culture, StringComparer.Ordinal)
                || cultures.Any(culture => culture is not ("es" or "en")))
                throw new InvalidOperationException("The sealed form publication cultures are invalid.");
            return new(Id, Number, NameJson!, SchemaJson!, Culture, cultures);
        }

        public override string ToString() => "FormVersionPresentationRow { Content = [REDACTED] }";
    }
}
