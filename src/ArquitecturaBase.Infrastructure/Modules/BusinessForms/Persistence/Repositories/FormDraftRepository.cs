using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories;

internal sealed class FormDraftRepository(
    ApplicationDbContext dbContext,
    IEnumerable<IStructuredFormRetirementSignal> retirementSignals)
    : IFormDraftRepository
{
    public Task LockRequestAsync(Guid actor, Guid requestId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Request(actor, requestId)], cancellationToken);

    public Task LockDefinitionsAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Definitions], cancellationToken);

    public Task LockDefinitionAsync(Guid definitionId, CancellationToken cancellationToken) =>
        dbContext.AcquireAdvisoryLocksAsync([FormAdvisoryLockKeys.Definition(definitionId)], cancellationToken);

    public Task LockCatalogsAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        catalogIds.Count == 0
            ? Task.CompletedTask
            : dbContext.AcquireAdvisoryLocksAsync([.. catalogIds.Distinct().Order().Select(FormAdvisoryLockKeys.Catalog)], cancellationToken);

    public Task LockPersonAttributesForReadingAsync(CancellationToken cancellationToken) =>
        dbContext.AcquireSharedAdvisoryLocksAsync([FormAdvisoryLockKeys.PersonAttributes], cancellationToken);

    public async Task LockDraftSourcesAsync(IReadOnlyCollection<Guid> catalogIds, IReadOnlyCollection<Guid> fixedItemIds,
        CancellationToken cancellationToken)
    {
        if (fixedItemIds.Count > 0)
        {
            var optionCatalogIds = await dbContext.Set<BusinessFormCatalogItem>()
                .Where(item => fixedItemIds.Contains(item.Id)).Select(item => item.CatalogId)
                .Distinct().ToArrayAsync(cancellationToken);
            catalogIds = [.. catalogIds, .. optionCatalogIds];
        }
        await LockCatalogsAsync(catalogIds, cancellationToken);
    }

    public Task<FormDefinitionIdentityRow?> FindIdentityAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormDefinition>()
            .Where(x => x.Id == id)
            .Select(x => new FormDefinitionIdentityRow(x.NameJson, x.Prefix, x.Revision))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<BusinessFormDefinition?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormDefinition>().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<BusinessFormDraftChange?> GetChangeAsync(Guid actor, Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormDraftChange>().SingleOrDefaultAsync(x => x.OperatorUserId == actor && x.RequestId == requestId, cancellationToken);

    public Task<bool> ExistsPrefixAsync(string prefix, Guid exceptId, CancellationToken cancellationToken) =>
        dbContext.Set<BusinessFormDefinition>().IgnoreQueryFilters([ModelBuilderExtensions.SoftDeleteFilter])
            .AnyAsync(x => x.Prefix == prefix && x.Id != exceptId, cancellationToken);

    public async Task<FormRetiredIdentities> FindRetiredIdentitiesAsync(Guid definitionId, IReadOnlyCollection<Guid> fieldIds,
        IReadOnlyCollection<Guid> choiceIds, CancellationToken cancellationToken)
    {
        if (fieldIds.Count == 0 && choiceIds.Count == 0) return FormRetiredIdentities.Empty;
        var identities = await dbContext.Set<BusinessFormRetiredIdentity>()
            .Where(identity => identity.DefinitionId == definitionId
                && ((identity.Kind == BusinessFormIdentityKind.Field && fieldIds.Contains(identity.IdentityId))
                    || (identity.Kind == BusinessFormIdentityKind.Choice && choiceIds.Contains(identity.IdentityId))))
            .Select(identity => new { identity.IdentityId, identity.Kind }).ToListAsync(cancellationToken);
        return new(identities.Where(identity => identity.Kind == BusinessFormIdentityKind.Field).Select(identity => identity.IdentityId).ToArray(),
            identities.Where(identity => identity.Kind == BusinessFormIdentityKind.Choice).Select(identity => identity.IdentityId).ToArray());
    }

    public void AddRetiredIdentities(Guid definitionId, FormRetiredIdentities identities)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormRetiredIdentity>().AddRange(
            identities.Fields.Select(id => BusinessFormRetiredIdentity.Create(definitionId, id, BusinessFormIdentityKind.Field))
                .Concat(identities.Choices.Select(id => BusinessFormRetiredIdentity.Create(definitionId, id, BusinessFormIdentityKind.Choice))));
    }

    public void Add(BusinessFormDefinition definition)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormDefinition>().Add(definition);
    }

    public void Remove(BusinessFormDefinition definition)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormDefinition>().Remove(definition);
        AddRetirementNotice();
    }

    public void AddChange(BusinessFormDraftChange change)
    {
        dbContext.RequireTransaction();
        dbContext.Set<BusinessFormDraftChange>().Add(change);
    }

    public void AddRetirementNotice()
    {
        dbContext.RequireTransaction();
        foreach (var signal in retirementSignals)
        {
            signal.NotifyUnused();
        }
    }

    public async Task UpdateExpiredResultsAsync(DateTime nowUtc, CancellationToken cancellationToken, Guid? definitionId = null)
    {
        dbContext.RequireTransaction();
        var query = dbContext.Set<BusinessFormDraftChange>().Where(x => x.ProtectedResult != null && x.ResultExpiresAtUtc <= nowUtc);
        if (definitionId is { } targetId) query = query.Where(x => x.DefinitionId == targetId);
        var expired = await query
            .OrderBy(x => x.ResultExpiresAtUtc).ThenBy(x => x.Id).Take(100).ToListAsync(cancellationToken);
        foreach (var change in expired) change.ExpireResult(nowUtc);
    }
}
