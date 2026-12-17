using System.Diagnostics.CodeAnalysis;

namespace ArquitecturaBase.Application.Models.Auth;

/// <summary>
/// El returnUrl de un ingreso tiene que ser una ruta local al endpoint de autorización, para evitar redirecciones
/// abiertas (sección 5.2 del spec).
/// </summary>
public static class ReturnUrls
{
    public const string AuthorizePath = "/connect/authorize";
    public const string DelegatedPath = AuthorizePath + "?delegated=";

    public static bool IsDelegated(string? returnUrl) =>
        returnUrl?.StartsWith(DelegatedPath, StringComparison.Ordinal) == true;

    /// <summary>Página de login del SPA: el backend manda ahí cuando falta la sesión o falla un ingreso externo.</summary>
    public const string LoginPath = "/login";
    public const string RegisterPath = "/registro";

    public static bool IsAuthorizeRequest([NotNullWhen(true)] string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl)
        && returnUrl.StartsWith(AuthorizePath, StringComparison.Ordinal)
        && (returnUrl.Length == AuthorizePath.Length || returnUrl[AuthorizePath.Length] == '?')
        && !returnUrl.Any(char.IsControl)
        && IsLoginTarget(returnUrl);

    private static bool IsLoginTarget(string returnUrl)
    {
        if (returnUrl.Length == AuthorizePath.Length) return true;
        if (IsDelegated(returnUrl))
        {
            var nonce = returnUrl[DelegatedPath.Length..];
            return nonce.Length == 48 && nonce.All(char.IsAsciiHexDigitUpper);
        }

        // Examinar las claves decodificadas, incluidos alias y duplicados, igual que la petición HTTP.
        var query = System.Web.HttpUtility.ParseQueryString(returnUrl[AuthorizePath.Length..]);
        return query.GetValues("delegated") is null && query.GetValues("client_id") is null or [DelegatedClient.WebClientId];
    }
}
