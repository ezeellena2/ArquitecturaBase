using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Application.Resources;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ArquitecturaBase.Api.Authentication;

/// <summary>Vincula el formulario a la cookie del navegador, la cuenta y el pedido exacto. El canje es atómico.</summary>
public sealed class DelegatedConsent(IOpenIddictTokenManager tokens, TimeProvider clock, ISystemSettingsService settings)
{
    private const string BrowserCookie = "__Host-Consent";
    private const string TicketType = "consent_form";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    public async Task<string> PageAsync(HttpContext http, DelegatedClient client, Guid userId, string account,
        CancellationToken cancellationToken)
    {
        var presentation = await settings.GetPresentationAsync(cancellationToken);
        var company = presentation.IsSuccess ? presentation.Value.Brand.AppName : client.Audience.Host;
        var browser = http.Request.Cookies[BrowserCookie] ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        http.Response.Cookies.Append(BrowserCookie, browser, new CookieOptions
        {
            Secure = true, HttpOnly = true, Path = "/", SameSite = SameSiteMode.Strict, MaxAge = Lifetime,
        });
        var fields = http.Request.Query.ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.Ordinal);
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            CreationDate = now, ExpirationDate = now.Add(Lifetime), Type = TicketType, Status = Statuses.Valid,
            Subject = userId.ToString("D"), ReferenceId = Reference(userId, fields, ticket, browser),
        }, cancellationToken);

        http.Response.Headers.CacheControl = "no-store";
        http.Response.OnStarting(() =>
        {
            http.Response.Headers.ContentSecurityPolicy =
                $"default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'self' {client.RedirectUri.AbsoluteUri}";
            return Task.CompletedTask;
        });
        var inputs = string.Concat(fields.Select(p => $"<input type=\"hidden\" name=\"{Escape(p.Key)}\" value=\"{Escape(p.Value)}\">"));
        var title = ConsentTexts.Get("Connect") + " " + client.Name;
        var offline = http.GetOpenIddictServerRequest()?.HasScope(Scopes.OfflineAccess) == true
            ? "<p>" + Escape(ConsentTexts.Get("Offline")) + "</p>" : string.Empty;
        return $$"""
            <!doctype html>
            <html lang="{{CultureInfo.CurrentUICulture.TwoLetterISOLanguageName}}">
            <meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{Escape(title)}}</title>
            <style>
            *{box-sizing:border-box}body{margin:0;min-height:100svh;display:grid;place-items:center;background:#f4f6f7;
            color:#1f3341;font:1rem/1.5 "Public Sans",system-ui,sans-serif;padding:16px}
            main{width:min(100%,28rem);border:1px solid #d6dee2;border-radius:10px;padding:24px;background:white;
            overflow-wrap:anywhere;box-shadow:0 4px 12px #1f33410d}h1{font-size:1.35rem;margin:0}p{color:#506575;margin:4px 0}
            dl{border-block:1px solid #dce2e5;padding:16px 0;display:grid;grid-template-columns:auto 1fr;gap:10px 18px}
            dt{font-weight:600}dd{margin:0}form{margin-top:22px;display:flex;flex-wrap:wrap;justify-content:end;gap:10px}
            button{font:inherit;font-weight:600;cursor:pointer;color:inherit;background:white;border:1px solid #bdc9cd;
            padding:9px 14px;border-radius:6px}button:last-child{background:#284554;color:white;border-color:#284554}
            button:focus-visible{outline:3px solid #bb830b;outline-offset:3px}
            </style>
            <main>
              <h1>{{Escape(title)}}</h1>
              <p>{{Escape(company)}} · {{Escape(account)}}</p>
              <dl><dt>{{ConsentTexts.Get("Resource")}}</dt><dd>{{Escape(client.Resource)}}</dd>
              <dt>{{ConsentTexts.Get("Access")}}</dt><dd>{{ConsentTexts.Get("Read")}}</dd></dl>
              <small>{{Escape(client.Audience.AbsoluteUri)}}</small>
              {{offline}}
              <form method="post" action="/connect/authorize">
                {{inputs}}<input type="hidden" name="ticket" value="{{ticket}}">
                <button name="decision" value="deny">{{ConsentTexts.Get("Cancel")}}</button>
                <button name="decision" value="approve">{{ConsentTexts.Get("Authorize")}}</button>
              </form>
            </main></html>
            """;
    }

    public async Task<bool> ApproveAsync(HttpRequest request, Guid userId, CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType || request.Cookies[BrowserCookie] is not { } browser) return false;
        var form = await request.ReadFormAsync(cancellationToken);
        if (form["ticket"].ToString() is not { Length: 64 } ticket || form.Any(p => p.Value.Count != 1)) return false;
        var fields = form.Where(p => p.Key is not ("ticket" or "decision"))
            .ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.Ordinal);
        var token = await tokens.FindByReferenceIdAsync(Reference(userId, fields, ticket, browser), cancellationToken);
        return token is not null && await tokens.GetTypeAsync(token, cancellationToken) == TicketType &&
            await tokens.GetExpirationDateAsync(token, cancellationToken) > clock.GetUtcNow() &&
            await tokens.HasStatusAsync(token, Statuses.Valid, cancellationToken) &&
            await tokens.TryRedeemAsync(token, cancellationToken) && form["decision"] == "approve";
    }

    private static string Escape(string value) => HtmlEncoder.Default.Encode(value);

    private static string Reference(Guid userId, Dictionary<string, string> fields, string ticket, string browser)
    {
        var query = QueryString.Create(fields.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => KeyValuePair.Create(p.Key, (string?)p.Value)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:D}|{ticket}|{browser}|{query}")));
    }
}
