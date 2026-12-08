namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Avisa al dueño de las acciones de registros estructurados que el estado de un envío o comprobante de una ejecución cambió, dentro de la
/// misma unidad de trabajo que guarda el cambio (ADR 0039, MW4). Sin módulos interesados, la colección registrada queda vacía.
/// </summary>
public interface IStructuredRecordActionSignal
{
    void NotifyUpdated(Guid runId);
}
