using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// ADR 0039 (MW3): corre una vuelta de la cola de acceso de WhatsApp y dice cuándo hace falta otra: <c>null</c> si no queda nada o
/// el host se apaga, cero si queda otro listo o ya esperó el ritmo de 6 s en memoria, o el plazo que el handler programa.
/// </summary>
public interface IWhatsAppAccessRoundService
{
    const string Channel = "whatsapp-access";

    static readonly IReadOnlyCollection<string> MessageTypes =
    [
        nameof(WhatsAppTextMessage),
        nameof(WhatsAppLinkButtonMessage),
        nameof(WhatsAppReplyButtonsMessage),
        nameof(WhatsAppLoginCodeMessage),
        nameof(WhatsAppInvitationMessage),
    ];

    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
