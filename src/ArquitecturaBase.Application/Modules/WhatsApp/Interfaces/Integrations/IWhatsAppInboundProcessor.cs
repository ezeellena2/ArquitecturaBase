using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// Corre los pasos de la entrada de un contacto (sección 7 del spec del ingreso con WhatsApp): los mensajes, los toques, las
/// ubicaciones, la planilla, el documento, la interpretación y el audio, cada uno en su propio scope, con la IA y Meta entre uno y
/// otro. Lo implementa Infrastructure; cuándo vuelve el contacto lo decide <c>IWhatsAppInboundRoundService</c> (ADR 0039).
/// </summary>
public interface IWhatsAppInboundProcessor
{
    Task<WhatsAppInboundRoundOutcome> RunContactAsync(Guid contactId, CancellationToken cancellationToken);
}
