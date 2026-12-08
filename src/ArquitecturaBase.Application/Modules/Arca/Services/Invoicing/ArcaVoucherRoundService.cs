using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Invoicing;

/// <summary>
/// Una ronda de emisión de comprobantes ARCA (ADR 0028, ADR 0039, MW5): drena las secuencias listas y sus PDFs enseguida después de
/// confirmar el CAE hasta que no quede trabajo inmediato, mide la carga y devuelve la espera hasta el próximo reintento o lease activo.
/// </summary>
internal sealed class ArcaVoucherRoundService(
    IArcaVoucherProcessor processor,
    IArcaVoucherReader reader,
    TimeProvider timeProvider) : IArcaVoucherRoundService
{
    private static readonly TimeSpan FallbackRetryDelay = TimeSpan.FromSeconds(30);

    public async Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
    {
        DateTime nowUtc;
        DateTime? nextDue;
        try
        {
            bool worked;
            do
            {
                worked = await processor.ProcessDueAsync(cancellationToken);
                worked |= await processor.ProcessDuePdfsAsync(cancellationToken);
            }
            while (worked && !cancellationToken.IsCancellationRequested);

            await processor.ObserveAsync(cancellationToken);
            nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            nextDue = await reader.FindNextDueAtAsync(nowUtc, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException($"ARCA voucher round failed ({exception.GetType().Name}).");
        }

        if (nextDue is not { } dueUtc)
        {
            return null;
        }

        var delay = dueUtc - nowUtc;
        return delay > TimeSpan.Zero ? delay : FallbackRetryDelay;
    }
}
