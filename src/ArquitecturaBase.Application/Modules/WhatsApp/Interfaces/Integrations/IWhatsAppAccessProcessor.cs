namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;

/// <summary>
/// ADR 0039 (MW3): manda el siguiente mensaje listo de la cola de acceso de WhatsApp, respetando la lease de Redis por destinatario.
/// Devuelve <c>false</c> sólo cuando el host se apaga antes de llamar a Meta y devolvió la fila a pendiente.
/// </summary>
public interface IWhatsAppAccessProcessor
{
    Task<bool> RunNextAsync(CancellationToken cancellationToken);
}
