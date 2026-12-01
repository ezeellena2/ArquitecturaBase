using System.ComponentModel.DataAnnotations;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>El tope de abuso del alta (<c>Helpdesk:RequestsPerHour</c>): pedidos por hora y por persona. Pasado, 429.</summary>
public sealed class HelpdeskRateLimitOptions
{
    [Range(1, 100000)] public int RequestsPerHour { get; set; } = 10;
}
