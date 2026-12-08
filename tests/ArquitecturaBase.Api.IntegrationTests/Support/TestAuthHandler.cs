using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>Autentica con el Id del header X-Test-UserId. Sin el header, la petición es anónima.</summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string UserIdHeader = "X-Test-UserId";
    public const string ExpiresAtUnixHeader = "X-Test-ExpiresAtUnix";

    /// <summary>Esquema por defecto de los tests: el de prueba si viene X-Test-UserId; si no, los tokens reales.</summary>
    public const string PolicySchemeName = "TestOrBearer";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserIdHeader, out var userId))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        List<Claim> claims = [new Claim(ClaimTypes.NameIdentifier, userId.ToString())];
        if (Request.Headers.TryGetValue(ExpiresAtUnixHeader, out var expiresAt) && !string.IsNullOrWhiteSpace(expiresAt))
        {
            claims.Add(new Claim("exp", expiresAt.ToString()));
        }

        var identity = new ClaimsIdentity(claims, SchemeName);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
