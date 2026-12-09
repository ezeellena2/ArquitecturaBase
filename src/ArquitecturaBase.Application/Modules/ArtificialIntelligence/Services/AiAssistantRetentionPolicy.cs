using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Interfaces.Persistence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantRetentionPolicy(IUserReader users, ISystemSettingsReader settings)
{
    public async Task<HashSet<Guid>> FindDeletedOwnersAsync(IEnumerable<Guid> ownerIds, CancellationToken cancellationToken)
    {
        var deletedOwners = new HashSet<Guid>();
        foreach (var owner in ownerIds.Distinct())
        {
            if (await users.FindByIdAsync(owner, cancellationToken) is null)
            {
                deletedOwners.Add(owner);
            }
        }

        return deletedOwners;
    }

    public async Task<TimeZoneInfo> FindDefaultZoneAsync(CancellationToken cancellationToken) =>
        BusinessDay.Zone((await settings.FindPresentationAsync(cancellationToken)).DefaultTimeZoneId);
}
