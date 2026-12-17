using System.Security.Cryptography;
using ArquitecturaBase.Application.Models.Auth;
using Microsoft.AspNetCore.DataProtection;

namespace ArquitecturaBase.Api.Authentication;

internal static class DelegatedLogin
{
    private const string Cookie = "__Host-DelegatedLogin";

    // El SPA sólo transporta el identificador. La solicitud de autorización viaja en una cookie protegida.
    public static string Start(HttpContext http, QueryString original)
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var lifetime = TimeSpan.FromMinutes(10);
        http.Response.Cookies.Append(Cookie, Protector(http, nonce).Protect(original.Value!, lifetime),
            new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = lifetime });
        return ReturnUrls.DelegatedPath + nonce;
    }

    public static void UseDelegatedLogin(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path == ReturnUrls.AuthorizePath && request.Query.TryGetValue("delegated", out var nonce))
            {
                var target = ReturnUrls.AuthorizePath + request.QueryString.Value;
                if (!HttpMethods.IsGet(request.Method) || !ReturnUrls.IsDelegated(target) || !ReturnUrls.IsAuthorizeRequest(target) ||
                    !request.Cookies.TryGetValue(Cookie, out var ticket))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                try
                {
                    request.QueryString = new QueryString(Protector(context, nonce.ToString()).Unprotect(ticket));
                }
                catch (CryptographicException)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }
                context.Response.Cookies.Delete(Cookie, new CookieOptions { Secure = true, Path = "/" });
            }
            await next(context);
        });
    }

    private static ITimeLimitedDataProtector Protector(HttpContext http, string nonce) =>
        http.RequestServices.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("DelegatedLogin", nonce).ToTimeLimitedDataProtector();
}
