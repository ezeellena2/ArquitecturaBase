using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories;

internal sealed class FormCatalogRepository(ApplicationDbContext dbContext) : IFormCatalogRepository
{
    public Task LockAsync(Guid catalogId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Catalog(catalogId)], cancellationToken);

    public Task LockDefinitionsAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Definitions], cancellationToken);

    public Task LockFoldersAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Folders], cancellationToken);

    public Task LockKeyAsync(string key, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.CatalogKey(key)], cancellationToken);

    public Task<Guid?> FindIdByKeyAsync(string key, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().Where(catalog => catalog.Key == key).Select(catalog => (Guid?)catalog.Id).SingleOrDefaultAsync(cancellationToken);

    public Task<BusinessFormCatalog?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);

    public Task<BusinessFormCatalog?> GetForDeletionAsync(Guid id, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        // The reference recorder takes a shared key lock on each catalog it resolves. Wait for those writes before reading uses.
        return dbContext.Set<BusinessFormCatalog>().FromSql($"""
            SELECT * FROM "BusinessFormCatalogs" WHERE "Id" = {id} FOR UPDATE
            """).SingleOrDefaultAsync(cancellationToken);
    }

    public Task<BusinessFormCatalog?> GetByCreationRequestAsync(Guid actorId, Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().SingleOrDefaultAsync(value => value.CreatedBy == actorId && value.CreationRequestId == requestId, cancellationToken);

    public Task<BusinessFormCatalog?> GetByProposalAsync(Guid proposalId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalog>().SingleOrDefaultAsync(value => value.ProposalId == proposalId, cancellationToken);

    public Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid catalogId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalogItem>().Where(value => value.CatalogId == catalogId).ToListAsync(cancellationToken);

    public void Add(BusinessFormCatalog catalog)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormCatalog>().Add(catalog);
    }

    // Only a catalog nothing has ever used, checked under the catalog lock.
    public void Remove(BusinessFormCatalog catalog)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormCatalog>().Remove(catalog);
    }

    public async Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        RemoveItems(await ListItemsAsync(catalogId, cancellationToken));
        var memberships = await dbContext.Set<BusinessFormFolderMembership>()
            .Where(membership => membership.ItemKind == FormFolderItemKind.Catalog && membership.ItemId == catalogId)
            .ToListAsync(cancellationToken);
        dbContext.Set<BusinessFormFolderMembership>().RemoveRange(memberships);
    }

    // Only an item nothing uses: the service checks it under the catalog lock. The deferred unique keys allow renumbering.
    public void RemoveItems(IEnumerable<BusinessFormCatalogItem> items)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormCatalogItem>().RemoveRange(items);
    }

    public void AddItems(IEnumerable<BusinessFormCatalogItem> items)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormCatalogItem>().AddRange(items);
    }
}
