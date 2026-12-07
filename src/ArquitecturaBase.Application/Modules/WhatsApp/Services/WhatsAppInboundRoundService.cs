using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// La vuelta de la entrada de un contacto (ADR 0039): corre sus pasos y dice cuándo hace falta otra. Lo que vence pronto espera acá,
/// en memoria, un tramo por paso (la ráfaga del agente, el lock de otro, un intento cercano), y vuelve enseguida; lo de más adelante
/// vuelve como un plazo, que el handler programa. Lo que espera a la IA no cuenta: su cierre despierta al contacto. No guarda: lee.
/// </summary>
internal sealed class WhatsAppInboundRoundService(
    IWhatsAppInboundProcessor processor,
    IWhatsAppAssistantReader assistant,
    IWhatsAppAudioReader audio,
    IWhatsAppSpreadsheetReader spreadsheets,
    IWhatsAppReceivedDocumentReader documents,
    TimeProvider timeProvider)
    : IWhatsAppInboundRoundService
{
    /// <summary>Lo que vuelve a mirarse antes de esto espera en memoria; lo de más adelante se programa y lo suelta la revisión de Wolverine.</summary>
    internal static readonly TimeSpan ShortWait = TimeSpan.FromSeconds(5);

    /// <summary>Entre dos vueltas de un contacto que todavía tiene algo por hacer: lo que esperaba el sondeo con pendientes.</summary>
    internal static readonly TimeSpan MinimumWait = TimeSpan.FromSeconds(2);

    /// <summary>Cuándo se mira de nuevo un contacto en el que falló un paso: la revisión de Wolverine.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        var outcome = await processor.RunContactAsync(contactId, cancellationToken);
        var next = outcome == WhatsAppInboundRoundOutcome.Skipped
            ? MinimumWait
            : await FindNextRoundAsync(contactId, outcome == WhatsAppInboundRoundOutcome.Failed, cancellationToken);
        if (next is { } wait && wait <= ShortWait)
        {
            await Task.Delay(wait, timeProvider, cancellationToken);
            return TimeSpan.Zero;
        }

        return next;
    }

    /// <summary>
    /// Enseguida (con la espera mínima) si la última fuente espera su turno mientras puede ser la ráfaga del agente; a su hora, la
    /// descarga de un audio, una planilla o un documento que espera su intento; a los 30 s si falló un paso; nunca si no queda nada.
    /// </summary>
    private async Task<TimeSpan?> FindNextRoundAsync(Guid contactId, bool failed, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime? due = failed ? nowUtc + RetryDelay : null;
        if (await assistant.FindWaitingSourceAsync(contactId, cancellationToken) is { } since && nowUtc - since < WhatsAppAssistantAgentLimits.BurstLimit)
        {
            due = nowUtc;
        }

        due = Earliest(due, await audio.FindNextAttemptAtAsync(contactId, nowUtc, cancellationToken));
        due = Earliest(due, await spreadsheets.FindNextAttemptAtAsync(contactId, nowUtc, cancellationToken));
        due = Earliest(due, await documents.FindNextAttemptAtAsync(contactId, nowUtc, cancellationToken));
        if (due is not { } next)
        {
            return null;
        }

        var wait = next - nowUtc;
        return wait < MinimumWait ? MinimumWait : wait;
    }

    private static DateTime? Earliest(DateTime? current, DateTime? candidate) =>
        current is { } known && (candidate is null || known <= candidate) ? known : candidate;
}
