using System.Security.Claims;
using System.Text.Encodings.Web;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.Modules.Helpdesk;

/// <summary>Authentication for the capture route only. The service applies request visibility after authentication.</summary>
internal sealed class HelpdeskPlaybackAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    HelpdeskPlaybackCookieProtector playback,
    IUserReader users,
    IPermissionService permissions) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SelectionScheme = "HelpdeskCapture";
    internal const string CookieScheme = "HelpdeskPlayback";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(HelpdeskPlaybackCookieProtector.CookieName, out var cookie)
            || !Guid.TryParse(Request.RouteValues["id"] as string, out var requestId)
            || !Guid.TryParse(Request.RouteValues["fileId"] as string, out var fileId)
            || playback.ReadActor(cookie, requestId, fileId) is not { } actorId)
        {
            return AuthenticateResult.Fail("Invalid video playback grant.");
        }

        var cancellationToken = Context.RequestAborted;
        if (await users.FindByIdAsync(actorId, cancellationToken) is not { IsActive: true }
            || !await permissions.HasPermissionAsync(actorId, HelpdeskPermissions.Request, cancellationToken))
        {
            return AuthenticateResult.Fail("Invalid video playback grant.");
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actorId.ToString("D"))], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
