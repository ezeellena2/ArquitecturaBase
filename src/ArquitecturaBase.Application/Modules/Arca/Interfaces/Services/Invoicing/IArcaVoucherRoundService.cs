namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;

/// <summary>Conduce una vuelta de la cola de emisión y PDFs de ARCA y devuelve cuándo programar la próxima revisión (MW5, ADR 0039).</summary>
public interface IArcaVoucherRoundService
{
    Task<TimeSpan?> RunAsync(CancellationToken cancellationToken);
}
