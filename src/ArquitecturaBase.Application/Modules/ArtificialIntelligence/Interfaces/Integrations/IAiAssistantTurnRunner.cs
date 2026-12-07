namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;

/// <summary>
/// Corre el siguiente turno pendiente del asistente y dice si tomó uno. Lo implementa Infrastructure: el coordinador abre un scope
/// por unidad, llama al proveedor entre una y otra y drena al apagarse (I12).
/// </summary>
public interface IAiAssistantTurnRunner
{
    Task<bool> ProcessNextAsync(CancellationToken cancellationToken);
}
