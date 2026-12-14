using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories;

internal sealed class FormRecordRepository(ApplicationDbContext dbContext) : IFormRecordRepository
{
    public Task LockSourceReceiptAsync(Guid sourceReceiptId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Capture(sourceReceiptId)], cancellationToken);
    public Task LockDefinitionsAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Definitions], cancellationToken);
    public Task LockDefinitionAsync(Guid definitionId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Definition(definitionId)], cancellationToken);
    public Task<BusinessFormCaptureReceipt?> GetReceiptAsync(Guid sourceReceiptId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCaptureReceipt>().SingleOrDefaultAsync(value => value.SourceReceiptId == sourceReceiptId, cancellationToken);
    public Task<BusinessFormDefinition?> GetDefinitionAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormDefinition>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
    public Task<BusinessFormVersion?> GetVersionAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormVersion>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
    public Task<bool> ExistsPublishedAsync(Guid versionId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormPublicationOperation>().AnyAsync(value => value.VersionId == versionId
            && value.State == FormPublicationState.Published, cancellationToken);
    public Task<bool> ExistsConversationVersionAsync(Guid definitionId, Guid versionId, CancellationToken cancellationToken) =>
        FormOfferableVersionQuery.ConversationVersions(dbContext)
            .AnyAsync(value => value.Id == versionId && value.DefinitionId == definitionId, cancellationToken);
    public async Task<IReadOnlyList<BusinessFormRecordCatalogField>> ListCatalogFieldHistoryAsync(Guid definitionId, IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormRecordCatalogField>().Where(value => value.DefinitionId == definitionId && catalogIds.Contains(value.CatalogId)).ToListAsync(cancellationToken);
    public void Add(BusinessFormRecordCatalogField field) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormRecordCatalogField>().Add(field); }
    public Task LockCatalogAsync(Guid catalogId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Catalog(catalogId)], cancellationToken);
    public async Task<IReadOnlySet<Guid>> ListInactiveCatalogItemIdsAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        var active = await dbContext.Set<BusinessFormCatalogItem>()
            .Where(item => item.CatalogId == catalogId && itemIds.Contains(item.Id) && item.IsActive).Select(item => item.Id).ToListAsync(cancellationToken);
        return itemIds.Except(active).ToHashSet();
    }
    public async Task<IReadOnlyList<FormCatalogItemFieldValuesRow>> ListCatalogFieldValuesAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) =>
        await (from item in dbContext.Set<BusinessFormCatalogItem>()
               join catalog in dbContext.Set<BusinessFormCatalog>() on item.CatalogId equals catalog.Id
               where itemIds.Contains(item.Id)
               select new FormCatalogItemFieldValuesRow(item.Id, item.CatalogId, catalog.FieldsJson, item.FieldValuesJson,
                   item.TextEs, item.TextEn)).ToListAsync(cancellationToken);
    public Task<BusinessFormRecord?> GetRecordAsync(Guid recordId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormRecord>().SingleOrDefaultAsync(record => record.Id == recordId, cancellationToken);
    public Task<BusinessFormTask?> GetOpenTaskAsync(Guid recordId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormTask>().SingleOrDefaultAsync(task => task.RecordId == recordId && task.State == FormTaskState.Open, cancellationToken);
    public async Task<IReadOnlyList<FormRecordFileRow>> ListFilesAsync(Guid recordId, CancellationToken cancellationToken) =>
        await (from file in dbContext.Set<BusinessFormRecordFile>()
               join stored in dbContext.Set<StoredFile>() on file.FileId equals stored.Id
               where file.RecordId == recordId
               orderby file.FieldId, file.Position
               select new FormRecordFileRow(file.RecordId, file.FieldId, file.FileId, file.Position, stored.Name, stored.ContentType,
                   stored.Size, stored.ThumbnailKey != null)).ToListAsync(cancellationToken);
    public void Add(BusinessFormRecordFile file) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormRecordFile>().Add(file); }
    public void Add(BusinessFormRecordReference reference) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormRecordReference>().Add(reference); }
    public void Add(BusinessFormRecord record) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormRecord>().Add(record); }
    public void Add(BusinessFormRecordValue value) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormRecordValue>().Add(value); }
    public void Add(BusinessFormCaptureReceipt receipt) { dbContext.RequireTransaction(); dbContext.Set<BusinessFormCaptureReceipt>().Add(receipt); }
}
