using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing.Messaging;

/// <summary>
/// Adaptador de RabbitMQ para <see cref="ArcaVouchersPending"/> (ADR 0028, ADR 0050, MW5): drena las secuencias listas y sus PDFs
/// enseguida después del CAE, y reprograma si queda un reintento futuro o una secuencia reservada.
/// </summary>
public sealed class ArcaVouchersPendingHandler(IArcaVoucherRoundService service)
{
    public Task<TimeSpan?> HandleAsync(ArcaVouchersPending message, CancellationToken cancellationToken) =>
        service.RunAsync(cancellationToken);
}
