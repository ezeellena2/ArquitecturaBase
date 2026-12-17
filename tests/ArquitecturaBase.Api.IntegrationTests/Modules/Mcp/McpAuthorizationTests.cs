using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

[Collection(ApiTestGroup.Name)]
public sealed class McpAuthorizationTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> published = factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Mcp:Published:UserSummary", "true")
            .UseSetting("Mcp:Published:Management", "true");
        if (Environment.GetEnvironmentVariable("AB352_SYNTHETIC_DAB") != "1")
            builder.ConfigureServices(services => services.AddHttpClient(McpInfrastructureRegistration.ManagementClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new McpManagementClientTests.Server()));
    });

    public ValueTask InitializeAsync() => new(published.Services.SeedDatabaseAsync(Ct));

    public ValueTask DisposeAsync() => published.DisposeAsync();

    private const string Callback = "https://claude.ai/api/mcp/auth_callback";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Audience(string resource) => "https://localhost/mcp/" + resource;

    [Theory]
    [InlineData("arquitecturabase", "gestion", "user_summary")]
    [InlineData("gestion", "arquitecturabase", "read_records")]
    public async Task Consent_issues_a_single_resource_grant_that_cannot_be_replayed_or_widened(
        string resource, string other, string tool)
    {
        using var client = published.CreateClient();
        using var challenge = await ListAsync(client, resource, null);
        Assert.Equal(HttpStatusCode.Unauthorized, challenge.StatusCode);
        var metadata = "https://localhost/.well-known/oauth-protected-resource/mcp/" + resource;
        Assert.Contains(metadata, challenge.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
        using var discovery = await client.GetAsync(new Uri(metadata), Ct);
        Assert.Equal(Audience(resource), (await discovery.ReadJsonAsync()).GetProperty("resource").GetString());

        var web = await client.LoginAsync(factory, ApiFactory.AdminEmail);
        using var wrong = await ListAsync(client, resource, web.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var verifier = Pkce.CreateVerifier();
        var url = AuthorizeUrl(resource, verifier);
        using var silent = await client.GetAsync(url + "&prompt=none", Ct);
        AssertNoCode(silent);
        using var consent = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.OK, consent.StatusCode);
        var html = await consent.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Claude", html, StringComparison.Ordinal);
        Assert.Contains(resource, html, StringComparison.Ordinal);
        var ticket = Ticket(html);
        using var changed = await DecideAsync(client, AuthorizeUrl(resource, Pkce.CreateVerifier()), ticket);
        AssertNoCode(changed);
        using var approved = await DecideAsync(client, url, ticket);
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);
        Assert.Equal(Callback, approved.Headers.Location!.GetLeftPart(UriPartial.Path));
        var code = QueryHelpers.ParseQuery(approved.Headers.Location.Query)["code"].ToString();
        Assert.NotEmpty(code);
        using var replay = await DecideAsync(client, url, ticket);
        AssertNoCode(replay);

        using var exchange = await GrantAsync(client, resource, new()
        {
            ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = Callback,
            ["grant_type"] = "authorization_code", ["resource"] = Audience(resource),
        });
        var tokens = await TokenResponse.ReadAsync(exchange);
        Assert.Null(tokens.IdToken);
        using var list = await ListAsync(client, resource, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var query = await ListAsync(client, resource + "?access_token=" + Uri.EscapeDataString(tokens.AccessToken), null);
        Assert.Equal(HttpStatusCode.Unauthorized, query.StatusCode);
        using var role = await ListAsync(client, resource, tokens.AccessToken, "admin");
        Assert.Equal(HttpStatusCode.Forbidden, role.StatusCode);
        var tools = (await list.ReadJsonAsync()).GetProperty("result").GetProperty("tools");
        Assert.Contains(tools.EnumerateArray(), item => item.GetProperty("name").GetString() == tool);
        if (resource == "gestion")
        {
            Assert.Contains(tools.EnumerateArray(), item => item.GetProperty("name").GetString() == "aggregate_records");
            Assert.Contains(tools.EnumerateArray(), item => item.GetProperty("name").GetString() == "describe_entities");
            using var write = await CallAsync(client, tokens.AccessToken, new { entity = "Products" }, resource, "delete_record");
            Assert.True((await write.ReadJsonAsync()).TryGetProperty("error", out _));
        }
        if (resource == "gestion" && Environment.GetEnvironmentVariable("AB352_SYNTHETIC_DAB") == "1")
        {
            using var read = await CallAsync(client, tokens.AccessToken, new { entity = "Products", select = "Name", first = 40 }, resource, tool);
            var result = (await read.ReadJsonAsync()).GetProperty("result");
            var projection = result.GetProperty("content")[0].GetProperty("text").GetString();
            Assert.Contains("Synthetic-AB352", projection, StringComparison.Ordinal);
            Assert.DoesNotContain("InternalNote", projection, StringComparison.Ordinal);
        }
        using var cross = await ListAsync(client, other, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, cross.StatusCode);
        using var api = await client.GetWithTokenAsync("/test/protected", tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        using var info = await client.GetWithTokenAsync("/connect/userinfo", tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, info.StatusCode);
        using var refresh = await GrantAsync(client, resource, new()
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.RefreshToken,
        });
        var rotated = await TokenResponse.ReadAsync(refresh);
        using var broaden = await GrantAsync(client, resource, new()
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = rotated.RefreshToken, ["resource"] = Audience(other),
        });
        Assert.Equal(HttpStatusCode.BadRequest, broaden.StatusCode);
        using var revoke = await client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = "claude-" + resource, ["token"] = rotated.RefreshToken,
        }), Ct);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        using var revoked = await ListAsync(client, resource, rotated.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var original = await ListAsync(client, resource, tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, original.StatusCode);
        using var webStillActive = await client.GetWithTokenAsync("/test/protected", web.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, webStillActive.StatusCode);
    }

    [Fact]
    public async Task Login_cannot_register_a_stranger_or_bypass_permission_or_consent()
    {
        using var client = published.CreateClient();
        var url = AuthorizeUrl("gestion", Pkce.CreateVerifier());
        using var login = await client.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var location = login.Headers.Location!.OriginalString;
        Assert.StartsWith("/login?", location, StringComparison.Ordinal);
        var returnUrl = QueryHelpers.ParseQuery(location[location.IndexOf('?', StringComparison.Ordinal)..])["returnUrl"].ToString();
        var email = TestEmails.Unique("delegated");
        var code = await client.RequestCodeAsync(factory, email);
        using var create = await client.PostJsonAsync("/account/login-code/verify", new { email, code, returnUrl, register = true, displayName = "Test" });
        Assert.NotEqual(HttpStatusCode.OK, create.StatusCode);
        using var anonymous = await client.GetAsync(url + "&prompt=none", Ct);
        AssertNoCode(anonymous);
        await client.SignInWithCodeAsync(factory, email);
        using var denied = await client.GetAsync(url, Ct);
        AssertNoCode(denied);
        Assert.NotEqual(HttpStatusCode.OK, denied.StatusCode);
    }

    [Fact]
    public async Task Existing_account_can_return_from_login_deny_and_reconnect_but_loses_access_after_a_role_change()
    {
        using var adminClient = published.CreateClient();
        var admin = await AdminUsersApi.WithTestSessionAsync(factory, adminClient);
        var email = TestEmails.Unique("delegate-admin");
        var userId = await admin.CreateOkAsync(new { email, roles = new[] { "Admin" } });
        using var client = published.CreateClient();
        var verifier = Pkce.CreateVerifier();
        const string resource = "arquitecturabase";
        var url = AuthorizeUrl(resource, verifier);
        using var login = await client.GetAsync(url, Ct);
        var location = login.Headers.Location!.OriginalString;
        var returnUrl = QueryHelpers.ParseQuery(location[location.IndexOf('?', StringComparison.Ordinal)..])["returnUrl"].ToString();
        Assert.StartsWith("/connect/authorize?delegated=", returnUrl, StringComparison.Ordinal);
        using var tampered = await client.GetAsync(returnUrl + "a", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        var pending = await client.RequestCodeAsync(factory, email);
        using var unconfirmed = await client.PostJsonAsync("/account/login-code/verify", new { email, code = pending, returnUrl });
        Assert.False(unconfirmed.IsSuccessStatusCode);
        Assert.False((await admin.AccountAsync(userId)).EmailConfirmed);

        using var registration = published.CreateClient();
        await registration.SignInWithCodeAsync(factory, email);
        var valid = await client.RequestCodeAsync(factory, email);
        using var signIn = await client.PostJsonAsync("/account/login-code/verify", new { email, code = valid, returnUrl });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        using var page = await client.GetAsync(returnUrl, Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var ticket = Ticket(await page.Content.ReadAsStringAsync(Ct));
        using var denied = await DecideAsync(client, url, ticket, "deny");
        AssertNoCode(denied);
        using var reused = await DecideAsync(client, url, ticket);
        AssertNoCode(reused);
        using var second = await client.GetAsync(url, Ct);
        using var approved = await DecideAsync(client, url, Ticket(await second.Content.ReadAsStringAsync(Ct)));
        var code = QueryHelpers.ParseQuery(approved.Headers.Location!.Query)["code"].ToString();
        using var exchange = await GrantAsync(client, resource, new()
        {
            ["code"] = code, ["code_verifier"] = verifier, ["redirect_uri"] = Callback,
            ["grant_type"] = "authorization_code", ["resource"] = Audience(resource),
        });
        var tokens = await TokenResponse.ReadAsync(exchange);
        using var call = await CallAsync(client, tokens.AccessToken, new { });
        var result = (await call.ReadJsonAsync()).GetProperty("result");
        Assert.Contains("activeCount", result.GetProperty("content")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        using var forged = await CallAsync(client, tokens.AccessToken, new { role = "Admin" });
        Assert.True((await forged.ReadJsonAsync()).TryGetProperty("error", out _));
        using var update = await admin.UpdateAsync(userId, new { roles = new[] { "User" } });
        Assert.True(update.IsSuccessStatusCode);
        using var blocked = await CallAsync(client, tokens.AccessToken, new { });
        Assert.True(blocked.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        using var blockedList = await ListAsync(client, resource, tokens.AccessToken);
        Assert.True(blockedList.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized);
        using var blockedRefresh = await GrantAsync(client, resource, new()
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.RefreshToken,
        });
        Assert.Equal(HttpStatusCode.BadRequest, blockedRefresh.StatusCode);
    }

    [Fact]
    public async Task External_login_does_not_create_a_delegated_account_and_mixed_grants_are_rejected()
    {
        using var client = published.CreateClient();
        var email = TestEmails.Unique("google-delegated");
        var url = AuthorizeUrl("gestion", Pkce.CreateVerifier());
        using var login = await client.GetAsync(url, Ct);
        var location = login.Headers.Location!.OriginalString;
        var returnUrl = QueryHelpers.ParseQuery(location[location.IndexOf('?', StringComparison.Ordinal)..])["returnUrl"].ToString();
        using var external = await client.PostJsonAsync("/test/external-login",
            new { providerKey = "google-" + email, email, name = "Ana", emailVerified = true });
        using var callback = await client.GetAsync("/account/external/callback?register=false&returnUrl=" + Uri.EscapeDataString(returnUrl), Ct);
        Assert.StartsWith("/login?", callback.Headers.Location!.OriginalString, StringComparison.Ordinal);
        await client.SignInWithCodeAsync(factory, ApiFactory.AdminEmail);
        foreach (var invalid in new[]
        {
            url + "&screen_hint=signup", url + "&resource=" + Uri.EscapeDataString(Audience("arquitecturabase")),
            url.Replace("gestion.read", "gestion.read%20api", StringComparison.Ordinal),
            url.Replace("gestion.read", "arquitecturabase.read", StringComparison.Ordinal),
            url.Replace("S256", "plain", StringComparison.Ordinal),
        })
        {
            using var response = await client.GetAsync(invalid, Ct);
            AssertNoCode(response);
        }
    }

    private static async Task<HttpResponseMessage> CallAsync(HttpClient client, string token, object arguments,
        string resource = "arquitecturabase", string tool = "user_summary")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Audience(resource))
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = tool, arguments } }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Disconnect_during_a_read_discards_the_result_and_preserves_the_other_grant()
    {
        var management = new DelayedRead();
        await using var host = published.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IMcpManagementClient>(management)));
        using var client = host.CreateClient();
        await client.SignInWithCodeAsync(factory, ApiFactory.AdminEmail);
        var own = await ConnectAsync("arquitecturabase");
        var sql = await ConnectAsync("gestion");
        var pending = CallAsync(client, sql.AccessToken, new { }, "gestion", "read_records");
        try
        {
            await management.Reading.Task.WaitAsync(TimeSpan.FromSeconds(12), Ct);
            using var revoke = await client.PostAsync("/connect/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = "claude-gestion", ["token"] = sql.AccessToken,
            }), Ct);
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        }
        finally
        {
            management.Release.TrySetResult();
        }
        using var blocked = await pending;
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        using var refresh = await GrantAsync(client, "gestion", new()
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = sql.RefreshToken,
        });
        Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        using var list = await ListAsync(client, "arquitecturabase", own.AccessToken);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        async Task<TokenResponse> ConnectAsync(string resource)
        {
            var verifier = Pkce.CreateVerifier();
            var url = AuthorizeUrl(resource, verifier);
            using var consent = await client.GetAsync(url, Ct);
            using var approved = await DecideAsync(client, url, Ticket(await consent.Content.ReadAsStringAsync(Ct)));
            using var exchange = await GrantAsync(client, resource, new()
            {
                ["grant_type"] = "authorization_code", ["resource"] = Audience(resource),
                ["code"] = QueryHelpers.ParseQuery(approved.Headers.Location!.Query)["code"].ToString(),
                ["code_verifier"] = verifier, ["redirect_uri"] = Callback,
            });
            return await TokenResponse.ReadAsync(exchange);
        }
    }

    private sealed class DelayedRead : IMcpManagementClient, IMcpManagementSession
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IMcpManagementSession?> OpenAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IMcpManagementSession?>(this);

        public Task<JsonElement?> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public async Task<JsonElement?> CallAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
        {
            Reading.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return JsonSerializer.SerializeToElement(new { text = "private" });
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static string AuthorizeUrl(string resource, string verifier) =>
        QueryHelpers.AddQueryString("/connect/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = "claude-" + resource, ["redirect_uri"] = Callback, ["response_type"] = "code",
            ["resource"] = Audience(resource), ["scope"] = resource + ".read offline_access",
            ["code_challenge"] = Pkce.ChallengeOf(verifier), ["code_challenge_method"] = "S256", ["state"] = "test",
        });

    private static string Ticket(string html) =>
        html.Split("name=\"ticket\" value=\"", StringSplitOptions.None)[1].Split('"')[0];

    private static Task<HttpResponseMessage> DecideAsync(HttpClient client, string url, string ticket, string decision = "approve")
    {
        var fields = QueryHelpers.ParseQuery(url[url.IndexOf('?', StringComparison.Ordinal)..])
            .ToDictionary(p => p.Key, p => p.Value.ToString(), StringComparer.Ordinal);
        fields.Add("ticket", ticket);
        fields.Add("decision", decision);
        return client.PostAsync("/connect/authorize", new FormUrlEncodedContent(fields), Ct);
    }

    private static void AssertNoCode(HttpResponseMessage response)
    {
        Assert.True((int)response.StatusCode is >= 300 and < 500);
        Assert.DoesNotContain("code=", response.Headers.Location?.OriginalString ?? "", StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> GrantAsync(HttpClient client, string resource, Dictionary<string, string> fields)
    {
        fields.Add("client_id", "claude-" + resource);
        return client.PostAsync("/connect/token", new FormUrlEncodedContent(fields), Ct);
    }

    private static async Task<HttpResponseMessage> ListAsync(HttpClient client, string resource, string? bearer, string? role = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Audience(resource))
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method = "tools/list" }),
        };
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (role is not null) request.Headers.Add("X-MS-API-ROLE", role);
        return await client.SendAsync(request, Ct);
    }
}
