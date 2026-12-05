using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;

/// <summary>
/// La clasificación con IA antes del alta (fase 5, JT50 a JT52): el paso que el worker del envío corre entre la reserva y el
/// efecto, en su propio scope. Decide con la IA de la instalación el componente y la prioridad del ticket, o por qué sale sin
/// ellos, y lo guarda con <see cref="IHelpdeskClassificationSteps"/>. Pedir y leer la IA no son efectos fuera del sistema
/// (ADR 0018): el único sigue siendo el alta.
/// </summary>
public interface IHelpdeskClassificationService
{
    /// <summary>
    /// Sin ticket y sin la clasificación decidida, la decide o la sigue esperando: devuelve el pedido con la clasificación de su
    /// ticket en el borrador, o cómo termina el intento sin llegar al alta (esperando a la IA, o fallido si no se pudieron leer las
    /// opciones de Jira). Con la clasificación ya decidida, o con el ticket creado, lo devuelve como llegó: un reintento usa la
    /// guardada y no la vuelve a pedir.
    /// </summary>
    Task<HelpdeskClassificationResponse> ClassifyAsync(HelpdeskDispatchWorkResponse work, CancellationToken cancellationToken);
}
