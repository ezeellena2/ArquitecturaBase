namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>
/// Conduce una vuelta de retiro de Flows desde su handler de Wolverine y programa el próximo aviso cuando quedan esperas o sesiones
/// abiertas con vencimiento (ADR 0039, MW4, H8).
/// </summary>
public interface IWhatsAppFlowDeprecationRoundService
{
    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
