namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;

/// <summary>Procesa secuencias fiscales vencidas, genera sus PDFs tras el CAE y publica métricas de la cola (MW5, ADR 0039).</summary>
public interface IArcaVoucherProcessor
{
    Task<bool> ProcessDueAsync(CancellationToken cancellationToken);

    Task<bool> ProcessDuePdfsAsync(CancellationToken cancellationToken);

    Task ObserveAsync(CancellationToken cancellationToken);
}
