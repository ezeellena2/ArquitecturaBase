using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Una falla que la app anotó como Error o Critical (fase 6, JT64), como la deja en la cola el proveedor de logs del módulo: la
/// categoría del log, su EventId, el tipo completo de la excepción (si hubo), la plantilla de la ruta de la Api (si el log la trae como
/// <c>Route</c>), el código del pedido o del proceso con la forma W3C (si había una actividad) y la hora. Nunca el mensaje ni la
/// excepción, que pueden traer datos de personas: con el código se la busca en los logs de la instalación.
/// </summary>
public sealed record HelpdeskFailure(
    string Category,
    int EventId,
    string? EventName,
    string? ExceptionType,
    string? Route,
    string? TraceId,
    DateTime OccurredAtUtc)
{
    /// <summary>
    /// La huella de la falla, una por falla distinta: el SHA-256 en hexadecimal de <c>categoría|EventId|tipo|ruta</c>, recortado al largo
    /// de la huella del pedido. No depende del código ni de la hora, que cambian cada vez.
    /// </summary>
    public string Fingerprint
    {
        get
        {
            var text = string.Join('|', Category, EventId.ToString(CultureInfo.InvariantCulture), FailureType, Route ?? "");
            var hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            return hex[..Math.Min(hex.Length, HelpdeskRequest.MaxFailureFingerprintLength)];
        }
    }

    /// <summary>Dónde pasó: la ruta de la Api o, sin ella (un proceso que corre solo), el último segmento de la categoría.</summary>
    public string Place
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Route)) return Route;
            var last = Category[(Category.LastIndexOf('.') + 1)..];
            return last.Length == 0 ? Category : last;
        }
    }

    /// <summary>
    /// Qué falló: el tipo completo de la excepción o, sin ella, el nombre del EventId; sin nombre, «Evento ‹número›», porque el pedido
    /// siempre lleva un tipo.
    /// </summary>
    public string FailureType =>
        !string.IsNullOrWhiteSpace(ExceptionType) ? ExceptionType
        : !string.IsNullOrWhiteSpace(EventName) ? EventName
        : "Evento " + EventId.ToString(CultureInfo.InvariantCulture);
}
