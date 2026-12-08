namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de relectura de documentos y devuelve cuándo corresponde volver a revisar (cero si queda otro lote listo, la espera
/// hasta que venza una reserva o cuota, o <see langword="null"/> si no queda trabajo programable).
/// </summary>
public interface IFormDocumentRereadRoundService
{
    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
