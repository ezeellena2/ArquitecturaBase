using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories;

internal sealed class FormCatalogRepository(ApplicationDbContext dbContext) : IFormCatalogRepository
{
    public Task LockAsync(Guid catalogId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Catalog(catalogId)], cancellationToken);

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

    public Task<List<BusinessFormCatalogItem>> ListItemsByIdAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormCatalogItem>().Where(value => value.CatalogId == catalogId && itemIds.Contains(value.Id)).ToListAsync(cancellationToken);

    // Each value is looked up on its own through the GIN index of the field values (jsonb_path_ops), so the catalog is not read.
    public Task<List<BusinessFormCatalogItem>> ListActiveItemsHoldingAsync(Guid catalogId, IReadOnlyCollection<string> containmentJsons,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken)
    {
        if (containmentJsons.Count == 0) return Task.FromResult(new List<BusinessFormCatalogItem>());
        var wanted = containmentJsons.ToArray();
        var except = exceptItemIds.ToArray();
        return dbContext.Set<BusinessFormCatalogItem>().FromSql($"""
            SELECT * FROM "BusinessFormCatalogItems"
            WHERE "Id" IN (
                SELECT holder."Id"
                FROM UNNEST({wanted}::jsonb[]) AS value(containment)
                CROSS JOIN LATERAL (
                    SELECT item."Id" FROM "BusinessFormCatalogItems" AS item
                    WHERE item."FieldValuesJson" @> value.containment AND item."CatalogId" = {catalogId} AND item."IsActive"
                      AND NOT (item."Id" = ANY ({except}))
                ) AS holder)
            """).ToListAsync(cancellationToken);
    }

    public async Task<FormCatalogItemFactsRow> FindItemFactsAsync(Guid catalogId, IReadOnlyCollection<string> codes,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken)
    {
        var items = dbContext.Set<BusinessFormCatalogItem>().Where(item => item.CatalogId == catalogId);
        var slots = await items.GroupBy(item => item.CatalogId)
            .Select(group => new { Count = group.Count(), Last = group.Max(item => item.Position) })
            .SingleOrDefaultAsync(cancellationToken);
        // A code is unique in any case, as the save compares it (OrdinalIgnoreCase).
        var wanted = codes.Select(code => code.ToUpperInvariant()).Distinct().ToArray();
        var except = exceptItemIds.ToArray();
        var taken = wanted.Length == 0 ? [] : await dbContext.Database.SqlQuery<string>($"""
            SELECT "Code" AS "Value" FROM "BusinessFormCatalogItems"
            WHERE "CatalogId" = {catalogId} AND upper("Code") = ANY ({wanted}) AND NOT ("Id" = ANY ({except}))
            """).ToListAsync(cancellationToken);
        return new FormCatalogItemFactsRow(slots?.Count ?? 0, slots?.Last ?? 0, taken);
    }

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

    // EC-6: one statement each, without loading up to 10,000 options. Nothing is skipped: the audit interceptor only fills
    // additions and changes of an option, a membership has no audit, and the reference triggers still run for each option.
    public async Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();
        await dbContext.Set<BusinessFormCatalogItem>().Where(item => item.CatalogId == catalogId).ExecuteDeleteAsync(cancellationToken);
        await dbContext.Set<BusinessFormFolderMembership>()
            .Where(membership => membership.ItemKind == FormFolderItemKind.Catalog && membership.ItemId == catalogId)
            .ExecuteDeleteAsync(cancellationToken);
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
