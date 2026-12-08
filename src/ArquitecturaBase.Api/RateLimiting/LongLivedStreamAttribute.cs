namespace ArquitecturaBase.Api.RateLimiting;

/// <summary>
/// Marca un endpoint de conexión abierta y de larga duración (por ejemplo, el canal SSE <c>GET /api/live-notices</c>, ADR 0043).
/// Queda excluido del semáforo de pedidos cortos en curso de <see cref="GlobalRequestLimits"/> y aplica sus propios topes de conexión.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class LongLivedStreamAttribute : Attribute;
