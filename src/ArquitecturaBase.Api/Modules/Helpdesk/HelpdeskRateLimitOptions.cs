using System.ComponentModel.DataAnnotations;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>
/// Los topes de abuso por persona (<c>Helpdesk:RequestsPerHour</c> y <c>Helpdesk:VideoUploadsPerHour</c>). Pasados, 429.
/// </summary>
public sealed class HelpdeskRateLimitOptions
{
    [Range(1, 100000)] public int RequestsPerHour { get; set; } = 10;

    [Range(1, 100000)] public int VideoUploadsPerHour { get; set; } = 10;
}
