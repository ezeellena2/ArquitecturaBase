namespace ArquitecturaBase.Application.Models.Emails;

/// <summary>
/// Aviso de Wolverine de que hay correos cifrados por mandar en <c>QueuedDeliveries</c> (ADR 0039, MW3). No lleva datos: el contenido
/// sigue cifrado en su tabla (ADR 0015), y lo publica la cola en la misma unidad de trabajo que guarda la fila.
/// </summary>
public sealed record EmailDeliveryPending;
