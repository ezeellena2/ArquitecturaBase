namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Avisa al dueño de formularios que un canal actualizó o terminó una operación de publicación (ADR 0039, MW4). Corre dentro de la
/// unidad de trabajo del canal: el adaptador publica su aviso con el outbox, sin transportar contenido ni acoplar módulos.
/// </summary>
public interface IStructuredFormPublicationSignal
{
    void NotifyUpdated(Guid operationId);
}
