using ArquitecturaBase.Domain.Modules.BusinessForms;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
public interface IFormActionRunRepository
{
    Task<Guid?> FindDefinitionIdAsync(Guid id, CancellationToken cancellationToken);
    Task<BusinessFormRecord?> GetRecordAsync(Guid recordId,CancellationToken cancellationToken);
    /// <summary>Who corrected any version of a response or passed it from a received document: they set its values, so they do not approve it (F4, AB-66).</summary>
    Task<IReadOnlyList<Guid>> ListValueSettersAsync(BusinessFormRecord record,CancellationToken cancellationToken);
    Task<BusinessFormActionRun?> GetAsync(Guid id,CancellationToken cancellationToken);
    Task<IReadOnlyList<BusinessFormActionRun>> ListForEventAsync(Guid recordId,string eventName,CancellationToken cancellationToken);
    /// <summary>The live issuances of a response, tracked (<see cref="BusinessFormActionRun.LiveIssuance"/>).</summary>
    Task<IReadOnlyList<BusinessFormActionRun>> ListLiveIssuancesAsync(Guid recordId,CancellationToken cancellationToken);
    Task<BusinessFormTask?> GetOpenTaskAsync(Guid recordId,CancellationToken cancellationToken);
    void Add(BusinessFormActionRun run);
    void AddTask(BusinessFormTask task);
    void AddPendingNotice();
}
