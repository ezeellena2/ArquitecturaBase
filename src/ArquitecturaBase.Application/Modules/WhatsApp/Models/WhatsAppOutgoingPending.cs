namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Aviso de Wolverine de que la salida de un contacto tiene algo por mandar (ADR 0039, MW2d): un envío nuevo del operador, del
/// asistente, de un formulario o de una regla, o uno que vuelve a la cola. Lleva sólo el id del contacto: su handler drena los
/// envíos de ese contacto en orden, y el contenido sigue cifrado en <c>WhatsAppOutgoingMessages</c>. Se publica en la unidad de
/// trabajo que guarda la fila.
/// </summary>
public sealed record WhatsAppOutgoingPending(Guid ContactId);
