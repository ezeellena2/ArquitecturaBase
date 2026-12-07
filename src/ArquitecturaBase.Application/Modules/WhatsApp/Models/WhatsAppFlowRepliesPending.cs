namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Aviso de Wolverine de que hay respuestas de Flow guardadas por procesar (ADR 0039). No lleva datos: su handler procesa
/// las pendientes, y las respuestas siguen cifradas en su tabla. Lo publica el guardado del webhook, en su unidad de trabajo.
/// </summary>
public sealed record WhatsAppFlowRepliesPending;
