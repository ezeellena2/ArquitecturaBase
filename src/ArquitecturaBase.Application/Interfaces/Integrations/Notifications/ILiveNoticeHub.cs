using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Integrations.Notifications;

public interface ILiveNoticeHub
{
    Result<LiveNoticeStreamResponse> TryOpen(
        Guid userId,
        IReadOnlySet<string> effectivePermissions,
        DateTimeOffset? sessionExpiresAtUtc);
}
