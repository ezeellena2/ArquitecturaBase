using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
public interface IFormDraftRepository
{
    Task LockRequestAsync(Guid actor, Guid requestId, CancellationToken cancellationToken);
    Task LockDefinitionsAsync(CancellationToken cancellationToken);
    Task LockDefinitionAsync(Guid definitionId, CancellationToken cancellationToken);
    Task LockCatalogsAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken);
    /// <summary>A draft that filters by a person's data only reads the attributes: it shares their lock (AB-360).</summary>
    Task LockPersonAttributesForReadingAsync(CancellationToken cancellationToken);
    Task LockDraftSourcesAsync(IReadOnlyCollection<Guid> catalogIds, IReadOnlyCollection<Guid> fixedItemIds,
        CancellationToken cancellationToken);
    Task<FormDefinitionIdentityRow?> FindIdentityAsync(Guid id, CancellationToken cancellationToken);
    Task<BusinessFormDefinition?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<BusinessFormDraftChange?> GetChangeAsync(Guid actor, Guid requestId, CancellationToken cancellationToken);
    Task<bool> ExistsPrefixAsync(string prefix, Guid exceptId, CancellationToken cancellationToken);
    Task<FormRetiredIdentities> FindRetiredIdentitiesAsync(Guid definitionId, IReadOnlyCollection<Guid> fieldIds,
        IReadOnlyCollection<Guid> choiceIds, CancellationToken cancellationToken);
    void AddRetiredIdentities(Guid definitionId, FormRetiredIdentities identities);
    void Add(BusinessFormDefinition definition);
    void Remove(BusinessFormDefinition definition);
    void AddChange(BusinessFormDraftChange change);
    void AddRetirementNotice();
    Task UpdateExpiredResultsAsync(DateTime nowUtc, CancellationToken cancellationToken, Guid? definitionId = null);
}
