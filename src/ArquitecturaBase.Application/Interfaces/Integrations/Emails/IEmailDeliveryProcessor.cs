namespace ArquitecturaBase.Application.Interfaces.Integrations.Emails;

/// <summary>
/// ADR 0039 (MW3): manda el siguiente correo listo de la cola cifrada, un intento por reserva. Devuelve <c>false</c> sólo cuando el
/// host se está apagando antes del cuerpo y devolvió la fila a pendiente, para que la vuelta no pida otra en la copia que cierra.
/// </summary>
public interface IEmailDeliveryProcessor
{
    Task<bool> RunNextAsync(CancellationToken cancellationToken);
}
