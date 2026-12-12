using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Channels;

/// <summary>Tipos de aviso en vivo aportados por el módulo WhatsApp (ADR 0043).</summary>
internal sealed class WhatsAppLiveNoticeTypeSource : ILiveNoticeTypeSource
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyCollection<string>> Declarations =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.Ordinal)
        {
            [WhatsAppLiveNotices.Chat] = [WhatsAppPermissions.Read],
            [WhatsAppLiveNotices.Thread] = [WhatsAppPermissions.Read],
            [WhatsAppLiveNotices.ReadState] = [WhatsAppPermissions.Read],
        };

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions => Declarations;
}
