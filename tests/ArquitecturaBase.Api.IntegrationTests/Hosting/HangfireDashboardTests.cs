using System.Net;
using System.Text.RegularExpressions;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Identity;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

/// <summary>
/// MW6 (AB-299, ADR 0039, H9): el panel <c>/hangfire</c> exige la cookie <see cref="IdentityConstants.ApplicationScheme"/>,
/// el permiso <c>settings.manage</c> y un token antifalsificación válido en todo <c>POST</c>, corta el acceso al cerrar sesión o
/// rotar <c>SecurityStamp</c>, habilita <c>'unsafe-inline'</c> en <c>script-src</c> únicamente bajo <c>/hangfire</c>, no cae en el
/// <c>index.html</c> del SPA y no entra en el límite por IP de pedidos anónimos.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class HangfireDashboardTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dashboard_requires_cookie_and_settings_manage_and_revokes_access_on_stamp_change_or_logout()
    {
        // 1. Sin sesión -> 401 ProblemDetails (nunca index.html ni redirección).
        using (var anonymous = factory.CreateClient())
        {
            using var response = await anonymous.SendAsync(HttpMethod.Get, "/hangfire", language: "es");
            var problem = await response.ReadJsonAsync();

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Http.Unauthorized", problem.GetProperty("code").GetString());
        }

        // 2. Usuario autenticado con cookie pero sin settings.manage -> 403 ProblemDetails.
        using (var regular = factory.CreateClient())
        {
            _ = await regular.LoginAsync(factory, TestEmails.Unique("hangfire-user"));
            using var response = await regular.SendAsync(HttpMethod.Get, "/hangfire", language: "es");
            var problem = await response.ReadJsonAsync();

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("Http.Forbidden", problem.GetProperty("code").GetString());
        }

        // 3. Administrador con cookie ApplicationScheme y settings.manage -> 200 en /hangfire y /hangfire/stats, y 404 ProblemDetails
        //    en subrutas inexistentes (nunca el index.html del SPA).
        using var admin = factory.CreateClient();
        var adminTokens = await admin.LoginAsync(factory, ApiFactory.AdminEmail);

        // 4. Bearer o X-Test-UserId sin la cookie ApplicationScheme -> 401 (el panel exige exclusivamente la cookie).
        using (var headerOnly = factory.CreateClient())
        {
            var adminId = await factory.ExecuteDbContextAsync(
                db => db.Users.Where(user => user.Email == ApiFactory.AdminEmail).Select(user => user.Id).SingleAsync(Ct));
            using var request = new HttpRequestMessage(HttpMethod.Get, "/hangfire");
            request.Headers.Add(TestAuthHandler.UserIdHeader, adminId.ToString());
            using var response = await headerOnly.SendAsync(request, Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        (string Header, string Token) csrf;
        using (var dashboard = await admin.GetAsync("/hangfire", Ct))
        {
            var html = await dashboard.Content.ReadAsStringAsync(Ct);

            Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
            Assert.Equal("text/html", dashboard.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Hangfire", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(ApiFactory.SpaMarker, html, StringComparison.Ordinal);
            csrf = ExtractCsrf(html);
        }

        using (var recurring = await admin.GetAsync("/hangfire/recurring", Ct))
        using (var stats = await PostWithCsrfAsync(admin, "/hangfire/stats", csrf, []))
        {
            Assert.Equal(HttpStatusCode.OK, recurring.StatusCode);
            Assert.Equal(HttpStatusCode.OK, stats.StatusCode);
        }

        using (var missing = await admin.SendAsync(HttpMethod.Get, "/hangfire/no-existe", language: "es"))
        {
            var problem = await missing.ReadJsonAsync();

            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("Http.NotFound", problem.GetProperty("code").GetString());
        }

        // 5. Rotar el SecurityStamp invalida la cookie en el próximo pedido (ValidationInterval = TimeSpan.Zero compara > 0).
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<UserManager<ApplicationUser>>();
            var account = await users.FindByEmailAsync(ApiFactory.AdminEmail);
            Assert.NotNull(account);
            var updated = await users.UpdateSecurityStampAsync(account!);
            Assert.True(updated.Succeeded);
        });
        factory.Clock.Advance(TimeSpan.FromSeconds(1));

        using (var afterStampRotation = await admin.SendAsync(HttpMethod.Get, "/hangfire", language: "es"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, afterStampRotation.StatusCode);
        }

        // 6. Al volver a ingresar y cerrar sesión (/connect/logout), deja de entrar en el acto.
        adminTokens = await admin.LoginAsync(factory, ApiFactory.AdminEmail);
        using (var backIn = await admin.GetAsync("/hangfire", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, backIn.StatusCode);
        }

        using var logout = await admin.PostAsync(
            "/connect/logout",
            new FormUrlEncodedContent(new Dictionary<string, string?>
            {
                ["id_token_hint"] = adminTokens.IdToken,
                ["post_logout_redirect_uri"] = ApiFactory.PostLogoutRedirectUri,
            }),
            Ct);
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);

        using var afterLogout = await admin.SendAsync(HttpMethod.Get, "/hangfire", language: "es");
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Dashboard_csp_stays_scoped_to_hangfire_and_authorized_endpoint_is_exempt_from_anonymous_rate_limit()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("RequestLimits:AnonymousPermitLimit", "5")
            .UseSetting("RequestLimits:AnonymousWindowSeconds", "60"));

        using var admin = host.CreateClient();
        _ = await admin.LoginAsync(factory, ApiFactory.AdminEmail);

        // Con AnonymousPermitLimit = 5, 12 pedidos seguidos a una ruta anónima sin política propia darían 429; /hangfire lleva
        // RequireAuthorization y responde 200 en todos.
        for (var i = 0; i < 6; i++)
        {
            using var dashboard = await admin.GetAsync("/hangfire", Ct);
            var csrf = ExtractCsrf(await dashboard.Content.ReadAsStringAsync(Ct));
            using var stats = await PostWithCsrfAsync(admin, "/hangfire/stats", csrf, []);

            Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
            Assert.Equal(HttpStatusCode.OK, stats.StatusCode);

            var hangfireCsp = dashboard.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("script-src 'self' 'unsafe-inline';", hangfireCsp, StringComparison.Ordinal);
        }

        // Fuera de /hangfire (incluso en un prefijo parecido como /hangfire-otro, / o /api/me), script-src sigue cerrado a 'self'.
        foreach (var path in new[] { "/", "/hangfire-otro", "/api/me" })
        {
            using var other = await admin.GetAsync(path, Ct);
            var appCsp = other.Headers.GetValues("Content-Security-Policy").Single();

            Assert.Contains("script-src 'self';", appCsp, StringComparison.Ordinal);
            Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", appCsp, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Dashboard_post_endpoints_reject_missing_or_forged_antiforgery_tokens_and_accept_valid_ones()
    {
        await factory.Services.GetRequiredService<HangfireRecurringJobRegistrar>().RegisterAllAsync(Ct);

        // 1. POST sin haber abierto el panel ni traer cookie/token antiforgery -> 403 Forbidden.
        using (var withoutPanel = factory.CreateClient())
        {
            _ = await withoutPanel.LoginAsync(factory, ApiFactory.AdminEmail);
            using var missingOnStats = await withoutPanel.PostAsync("/hangfire/stats", new FormUrlEncodedContent([]), Ct);
            using var missingOnTrigger = await withoutPanel.PostAsync(
                "/hangfire/recurring/trigger",
                new FormUrlEncodedContent([new KeyValuePair<string, string>("jobs[]", QueuedDeliveriesRetentionJob.Id)]),
                Ct);

            Assert.Equal(HttpStatusCode.Forbidden, missingOnStats.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, missingOnTrigger.StatusCode);
        }

        // 2. El primer GET /hangfire entrega la cookie antifalsificación (__Host-, Path=/, Secure, HttpOnly, SameSite=Strict) y el token en el HTML.
        using var admin = factory.CreateClient();
        _ = await admin.LoginAsync(factory, ApiFactory.AdminEmail);

        (string Header, string Token) csrf;
        using (var dashboard = await admin.GetAsync("/hangfire", Ct))
        {
            Assert.Equal(HttpStatusCode.OK, dashboard.StatusCode);
            var setCookies = dashboard.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];
            var antiforgeryCookie = Assert.Single(setCookies, header => header.StartsWith("__Host-", StringComparison.Ordinal));
            Assert.Contains("path=/;", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("path=/hangfire", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("secure", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", antiforgeryCookie, StringComparison.OrdinalIgnoreCase);

            csrf = ExtractCsrf(await dashboard.Content.ReadAsStringAsync(Ct));
        }

        // 3. Con la cookie antiforgery presente pero sin el encabezado o con un token fraguado -> 403 Forbidden.
        using (var withoutHeader = await admin.PostAsync(
            "/hangfire/recurring/trigger",
            new FormUrlEncodedContent([new KeyValuePair<string, string>("jobs[]", QueuedDeliveriesRetentionJob.Id)]),
            Ct))
        using (var forgedHeader = await PostWithCsrfAsync(
            admin,
            "/hangfire/recurring/trigger",
            (csrf.Header, csrf.Token + "-forged"),
            [new KeyValuePair<string, string>("jobs[]", QueuedDeliveriesRetentionJob.Id)]))
        {
            Assert.Equal(HttpStatusCode.Forbidden, withoutHeader.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, forgedHeader.StatusCode);
        }

        // 4. Con cookie + encabezado CSRF válido emitido por el panel -> 200 OK.
        using (var validStats = await PostWithCsrfAsync(admin, "/hangfire/stats", csrf, []))
        using (var validTrigger = await PostWithCsrfAsync(
            admin,
            "/hangfire/recurring/trigger",
            csrf,
            [new KeyValuePair<string, string>("jobs[]", QueuedDeliveriesRetentionJob.Id)]))
        {
            Assert.Equal(HttpStatusCode.OK, validStats.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, validTrigger.StatusCode);
        }
    }

    private static (string Header, string Token) ExtractCsrf(string html)
    {
        var header = CsrfHeaderMeta().Match(html);
        var token = CsrfTokenMeta().Match(html);
        Assert.True(header.Success, "GET /hangfire did not emit <meta name=\"csrf-header\">.");
        Assert.True(token.Success, "GET /hangfire did not emit <meta name=\"csrf-token\">.");
        return (WebUtility.HtmlDecode(header.Groups["value"].Value), WebUtility.HtmlDecode(token.Groups["value"].Value));
    }

    private static Task<HttpResponseMessage> PostWithCsrfAsync(
        HttpClient client,
        string url,
        (string Header, string Token) csrf,
        IEnumerable<KeyValuePair<string, string>> form)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(form),
        };
        request.Headers.Add(csrf.Header, csrf.Token);
        return client.SendAsync(request, Ct);
    }

    [GeneratedRegex("<meta\\s+name=\"csrf-header\"\\s+content=\"(?<value>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex CsrfHeaderMeta();

    [GeneratedRegex("<meta\\s+name=\"csrf-token\"\\s+content=\"(?<value>[^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex CsrfTokenMeta();
}
