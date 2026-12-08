namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Avisa a los canales instalados que alguna versión publicada de un formulario pudo dejar de usarse —reemplazada, dada de baja,
/// eliminada o de una publicación descartada o fallida— (ADR 0039, MW4). Corre dentro de la unidad de trabajo del dueño, sin
/// transportar contenido ni acoplar módulos.
/// </summary>
public interface IStructuredFormRetirementSignal
{
    void NotifyUnused();
}
