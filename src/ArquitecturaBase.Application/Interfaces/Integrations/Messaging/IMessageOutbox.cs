namespace ArquitecturaBase.Application.Interfaces.Integrations.Messaging;

/// <summary>
/// Encola un mensaje para que lo procese su handler cuando confirme la unidad de trabajo en curso (ADR 0039): se guarda en
/// su misma transacción, y si no confirma, no sale. El mensaje lleva sólo ids: el contenido queda en las tablas del caso de
/// uso, cifrado cuando hace falta (ADR 0015). Publicar fuera de una unidad de trabajo es un error.
/// </summary>
public interface IMessageOutbox
{
    void Publish<TMessage>(TMessage message)
        where TMessage : class;
}
