namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Aviso de Wolverine de que la entrada de un contacto tiene algo por procesar (ADR 0039): un mensaje nuevo, el cierre de una
/// operación de la IA, un pedido del operador o una captura completa. Lleva sólo el id del contacto: su handler corre la vuelta
/// de ese contacto, y los mensajes siguen cifrados en sus tablas. Se publica en la unidad de trabajo que guarda la fila.
/// </summary>
public sealed record WhatsAppInboundPending(Guid ContactId);
