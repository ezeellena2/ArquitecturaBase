using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Channels;

internal sealed class HelpdeskLiveNoticeTypeSource : ILiveNoticeTypeSource
{
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions { get; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
        {
            [HelpdeskLiveNotices.Sync] = [HelpdeskPermissions.Request],
        };
}
