using ArquitecturaBase.Application.Common;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;

namespace ArquitecturaBase.Api.RequestContext;

/// <summary>IP y user agent de la petición, para la auditoría de ingresos. LoginAudit recorta el user agent.</summary>
internal sealed class RequestInfo(IHttpContextAccessor httpContextAccessor) : IRequestInfo
{
    private HttpContext? Context => CacheFactoryScope.IsActive ? null : httpContextAccessor.HttpContext;

    public string? IpAddress => Context?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent
    {
        get
        {
            var userAgent = Context?.Request.Headers.UserAgent.ToString();

            return string.IsNullOrEmpty(userAgent) ? null : userAgent;
        }
    }
}
