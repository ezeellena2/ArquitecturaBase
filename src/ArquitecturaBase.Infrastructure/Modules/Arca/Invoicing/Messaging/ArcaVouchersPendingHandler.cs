using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using Wolverine;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing.Messaging;

/// <summary>
/// Adaptador de Wolverine para <see cref="ArcaVouchersPending"/> (ADR 0028, ADR 0039, MW5): drena las secuencias listas y sus PDFs
/// enseguida después del CAE, y reprograma si queda un reintento futuro o una secuencia reservada.
/// </summary>
public sealed class ArcaVouchersPendingHandler(IArcaVoucherRoundService service)
{
    public async Task<object?> HandleAsync(ArcaVouchersPending message, CancellationToken cancellationToken) =>
        await service.RunAsync(cancellationToken) switch
        {
            null => null,
            { } delay when delay <= TimeSpan.Zero => message,
            { } delay => message.DelayedFor(delay),
        };
}
