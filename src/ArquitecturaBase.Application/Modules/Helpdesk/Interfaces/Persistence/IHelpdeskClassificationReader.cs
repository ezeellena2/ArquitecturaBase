using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>
/// Lo único que lee la capacidad que clasifica un pedido (fase 5), sin seguimiento: las opciones de Jira guardadas con él, contra las
/// que valida lo que propone la IA. No da textos ni datos de la persona.
/// </summary>
public interface IHelpdeskClassificationReader
{
    /// <summary>Los componentes y las prioridades que se le dieron a la IA; null si el pedido no existe o no pidió la clasificación.</summary>
    Task<HelpdeskClassificationOptions?> FindOptionsAsync(Guid requestId, CancellationToken cancellationToken);
}
