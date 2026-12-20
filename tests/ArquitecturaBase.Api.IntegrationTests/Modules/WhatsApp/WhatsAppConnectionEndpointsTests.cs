using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Caching;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppConnectionEndpointsTests(ApiFactory factory)
{
    private const string Route = "/api/whatsapp/settings/connection";
    private const string ExpandedRoute = Route + "?includeIssues=true";
    private const string PhoneId = "100000000000001";
    private const string WabaId = "200000000000002";
    private const string AppId = "300000000000003";
    private const string AccessToken = "test-connection-access-token";
    private const string AppSecret = "test-connection-app-secret";
    private const string VerifyToken = "test-connection-verify-token";

    // El webhook de esta instalación: el origen público de ApiFactory (Authentication:Issuer) más la ruta del webhook.
    private const string OwnWebhook = "https://localhost/webhooks/whatsapp";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_connection_requires_the_settings_permission_and_the_installed_module()
    {
        using var meta = new MetaStub(_ => throw new InvalidOperationException("Meta must not be called."));
        await using var host = Host(meta);
        using var anonymous = host.CreateClient();
        using var readOnly = await OperatorAsync(host, Permissions.Users.Read);
        await using var disabled = factory.WithWebHostBuilder(builder => builder.UseSetting("Modules:WhatsApp:Enabled", "false"));
        using var disabledClient = await OperatorAsync(disabled, Permissions.Settings.Manage);

        using var noSession = await anonymous.GetAsync(Route, Ct);
        using var forbidden = await readOnly.GetAsync(Route, Ct);
        using var missing = await disabledClient.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Empty(meta.Paths);
        await CaptureAsync(noSession, "unauthorized");
        await CaptureAsync(forbidden, "forbidden");
        await CaptureAsync(missing, "not-found");
    }

    [Fact]
    public async Task The_connection_rejects_an_invalid_expansion_without_calling_Meta()
    {
        using var meta = new MetaStub(_ => throw new InvalidOperationException("Meta must not be called."));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(Route + "?includeIssues=invalid", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(meta.Paths);
        await CaptureAsync(response, "invalid-inclusion");
    }

    [Fact]
    public async Task A_module_without_a_number_reports_its_configuration_without_calling_Meta()
    {
        using var meta = new MetaStub(_ => throw new InvalidOperationException("Meta must not be called."));
        await using var host = Host(meta, configured: false);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("not_configured", body.GetProperty("state").GetString());
        Assert.False(body.GetProperty("secrets").GetProperty("hasAccessToken").GetBoolean());
        Assert.Equal(["unknown", "unknown"], body.GetProperty("templates").EnumerateArray()
            .Select(row => row.GetProperty("status").GetString()));
        Assert.Empty(meta.Paths);
        await CaptureAsync(response, "not-configured");
    }

    [Fact]
    public async Task The_connection_discloses_only_checked_metadata_and_limits_each_operator()
    {
        using var meta = new MetaStub(ConnectedMeta);
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);
        using var anotherOperator = await OperatorAsync(host, Permissions.Settings.Manage);

        using var first = await client.GetAsync(Route, Ct);
        // «Volver a comprobar» pregunta otra vez; otro operador lee lo comprobado sin llamar a Meta (AB-361).
        using var recheck = await client.GetAsync(ExpandedRoute + "&refresh=true", Ct);
        using var limited = await client.GetAsync(ExpandedRoute, Ct);
        using var independent = await anotherOperator.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, recheck.StatusCode);
        Assert.Equal(HttpStatusCode.OK, independent.StatusCode);
        Assert.Equal("no-store", first.Headers.CacheControl?.ToString());
        var body = await first.ReadJsonAsync();
        Assert.Equal("connected", body.GetProperty("state").GetString());
        Assert.Equal(PhoneId, body.GetProperty("phoneNumberId").GetString());
        Assert.Equal(WabaId, body.GetProperty("wabaId").GetString());
        Assert.Equal(AppId, body.GetProperty("metaAppId").GetString());
        Assert.Equal("Integration App", body.GetProperty("metaAppName").GetString());
        Assert.Equal(OwnWebhook, body.GetProperty("webhookCallbackUrl").GetString());
        Assert.All(body.GetProperty("secrets").EnumerateObject(), value => Assert.True(value.Value.GetBoolean()));
        Assert.Equal(["approved", "approved"], body.GetProperty("templates").EnumerateArray()
            .Select(row => row.GetProperty("status").GetString()));
        foreach (var secret in new[] { AccessToken, AppSecret, VerifyToken, "private-callback-query" })
        {
            Assert.DoesNotContain(secret, body.GetRawText(), StringComparison.Ordinal);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(int.Parse(Assert.Single(limited.Headers.GetValues("Retry-After")), CultureInfo.InvariantCulture) > 0);
        Assert.True((await limited.ReadJsonAsync()).GetProperty("retryAfter").GetInt32() > 0);
        Assert.Equal(2, meta.Paths.Count(path => path.EndsWith("/debug_token", StringComparison.Ordinal)));
        await CaptureAsync(recheck, "connected");
        await CaptureAsync(limited, "too-many-requests");
    }

    // AB-361 (R4): lo que Meta contestó lo comparten las copias de la Api por cinco minutos, con una clave sin las credenciales, y
    // «Volver a comprobar» le pregunta otra vez.
    [Fact]
    public async Task Another_host_reads_the_checked_state_from_redis_and_checking_again_asks_Meta()
    {
        using var meta = new MetaStub(ConnectedMeta);
        var prefix = RedisCacheTests.NewPrefix();
        await using var first = Host(meta, prefix: prefix);
        await using var second = Host(meta, prefix: prefix);
        using var client = await OperatorAsync(first, Permissions.Settings.Manage);
        using var other = await OperatorAsync(second, Permissions.Settings.Manage);

        using var checkedState = await client.GetAsync(Route, Ct);
        var calls = meta.Paths.Count;
        using var shared = await other.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, checkedState.StatusCode);
        Assert.Equal(HttpStatusCode.OK, shared.StatusCode);
        Assert.True(calls > 0);
        Assert.Equal(calls, meta.Paths.Count);
        Assert.Equal("connected", (await shared.ReadJsonAsync()).GetProperty("state").GetString());
        Assert.Equal((await checkedState.ReadJsonAsync()).GetProperty("checkedAtUtc").GetDateTimeOffset(),
            (await shared.ReadJsonAsync()).GetProperty("checkedAtUtc").GetDateTimeOffset());

        using var checkedAgain = await other.GetAsync(ExpandedRoute + "&refresh=true", Ct);
        Assert.Equal(HttpStatusCode.OK, checkedAgain.StatusCode);
        Assert.Equal(2 * calls, meta.Paths.Count);

        var redis = second.Services.GetRequiredService<IConnectionMultiplexer>();
        var database = redis.GetDatabase();
        var server = redis.GetServer(Assert.Single(redis.GetEndPoints()));
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(database.Database, $"{prefix}:v1:{{whatsapp:connection:*}}:data").WithCancellation(Ct))
            keys.Add(key);
        var stored = Assert.Single(keys).ToString();
        Assert.Contains(PhoneId, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(AccessToken, stored, StringComparison.Ordinal);
        Assert.InRange(Assert.IsType<TimeSpan>(await database.KeyTimeToLiveAsync(stored)), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_copy_with_a_renewed_token_checks_again_instead_of_reading_the_previous_check()
    {
        using var meta = new MetaStub(ConnectedMeta);
        using var renewedMeta = new MetaStub(_ => Json("{\"error\":{\"code\":190}}", HttpStatusCode.BadRequest));
        var prefix = RedisCacheTests.NewPrefix();
        await using var previous = Host(meta, prefix: prefix);
        await using var renewed = Host(renewedMeta, prefix: prefix, accessToken: "renewed-connection-access-token");
        using var before = await OperatorAsync(previous, Permissions.Settings.Manage);
        using var after = await OperatorAsync(renewed, Permissions.Settings.Manage);

        using var first = await before.GetAsync(Route, Ct);
        using var second = await after.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("connected", (await first.ReadJsonAsync()).GetProperty("state").GetString());
        Assert.NotEmpty(renewedMeta.Paths);
        Assert.Equal("degraded", (await second.ReadJsonAsync()).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_check_that_Meta_could_not_answer_is_not_kept_and_the_next_read_asks_again()
    {
        var available = false;
        using var meta = new MetaStub(request => Volatile.Read(ref available) ? ConnectedMeta(request) : Json("{}", HttpStatusCode.ServiceUnavailable));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var unavailable = await client.GetAsync(Route, Ct);
        Volatile.Write(ref available, true);
        using var connected = await client.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        Assert.Equal("connected", (await connected.ReadJsonAsync()).GetProperty("state").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2)]
    [InlineData(HttpStatusCode.BadRequest, 80008)]
    public async Task A_temporary_Meta_failure_returns_a_localized_problem_without_its_response_body(HttpStatusCode status, int code)
    {
        using var meta = new MetaStub(_ => Json($$"""{"error":{"code":{{code}},"message":"private provider detail"} }""", status));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("WhatsApp.Connection.MetaUnavailable", body.GetProperty("code").GetString());
        Assert.True(body.TryGetProperty("traceId", out _));
        Assert.DoesNotContain("private provider detail", body.GetRawText(), StringComparison.Ordinal);
        if (status == HttpStatusCode.ServiceUnavailable)
        {
            await CaptureAsync(response, "meta-unavailable");
        }
    }

    [Fact]
    public async Task An_expired_system_token_is_inspected_with_the_apps_credential()
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith("/debug_token", StringComparison.Ordinal)
            ? ExpiredToken(request)
            : Json("""{"error":{"code":190,"error_subcode":463,"message":"private provider detail"}}""", HttpStatusCode.BadRequest));
        await using var host = Host(meta, metaAppId: AppId);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal("WhatsApp.Connection.TokenExpired", body.GetProperty("issueCode").GetString());
        Assert.Equal("WhatsApp.Connection.TokenExpired", body.GetProperty("issues").GetProperty("accessToken").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("issues").GetProperty("webhook").ValueKind);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1710000000), body.GetProperty("tokenExpiresAtUtc").GetDateTimeOffset());
        Assert.True(body.GetProperty("secrets").GetProperty("hasAccessToken").GetBoolean());
        Assert.DoesNotContain("private provider detail", body.GetRawText(), StringComparison.Ordinal);
        await CaptureAsync(response, "token-expired");
    }

    [Fact]
    public async Task A_transient_token_inspection_failure_does_not_replace_the_previous_check()
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith("/debug_token", StringComparison.Ordinal)
            ? Json("{}", HttpStatusCode.ServiceUnavailable)
            : Json("""{"error":{"code":190}}""", HttpStatusCode.BadRequest));
        await using var host = Host(meta, metaAppId: AppId);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("WhatsApp.Connection.MetaUnavailable", (await response.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_valid_token_without_messaging_permission_is_not_connected()
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith("/debug_token", StringComparison.Ordinal)
            ? ValidToken(canSend: false)
            : ConnectedMeta(request));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(Route, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal("WhatsApp.Connection.PermissionDenied", body.GetProperty("issueCode").GetString());
    }

    [Fact]
    public async Task A_number_from_a_different_business_account_is_not_connected()
    {
        using var meta = new MetaStub(ConnectedMeta);
        await using var host = Host(meta, wabaIdOverride: "400000000000004");
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal("WhatsApp.Connection.AccountMismatch", body.GetProperty("issueCode").GetString());
        Assert.Equal("WhatsApp.Connection.AccountMismatch", body.GetProperty("issues").GetProperty("businessAccount").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("issues").GetProperty("webhook").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("webhookCallbackUrl").ValueKind);
        Assert.Single(meta.Paths);
        await CaptureAsync(response, "account-mismatch");
    }

    [Theory]
    [InlineData("PHONE_NUMBER", "Your display name has not been approved yet. Your message limit will increase after the display name is approved.", "PhoneDisplayNamePending")]
    [InlineData("PHONE_NUMBER", "Private Meta detail.", "PhoneMessagingLimited")]
    [InlineData("WABA", "Your display name has not been approved yet.", "PhoneMessagingLimited")]
    public async Task A_connected_number_reports_why_messaging_is_limited(
        string entityType, string metaDetail, string issue)
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith($"/{PhoneId}", StringComparison.Ordinal)
            ? Json($$"""
                {"display_phone_number":"+54 9 351 555 0100","status":"CONNECTED",
                 "health_status":{"can_send_message":"LIMITED","entities":[
                   {"entity_type":"WABA","id":"{{WabaId}}"},
                   {"entity_type":"{{entityType}}","can_send_message":"LIMITED","additional_info":["{{metaDetail}}"]}]},
                 "webhook_configuration":{"phone_number":"{{OwnWebhook}}"} }
                """)
            : ConnectedMeta(request));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal($"WhatsApp.Connection.{issue}", body.GetProperty("issueCode").GetString());
        Assert.Equal($"WhatsApp.Connection.{issue}", body.GetProperty("issues").GetProperty("number").GetString());
        Assert.Equal("+54 9 351 555-0100", body.GetProperty("displayPhoneNumber").GetString());
        Assert.DoesNotContain(metaDetail, body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_webhook_that_delivers_to_another_installation_is_not_connected()
    {
        // M6: sin webhook propio, el número cae al de la app, que puede ser el de otra instalación (dev).
        const string elsewhere = "https://another-installation.example.test/webhooks/whatsapp";
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith($"/{PhoneId}", StringComparison.Ordinal)
            ? Json($$"""
                {"display_phone_number":"+54 9 351 555 0100","verified_name":"Integration Business","status":"CONNECTED",
                 "health_status":{"can_send_message":"AVAILABLE","entities":[{"entity_type":"WABA","id":"{{WabaId}}"}]},
                 "webhook_configuration":{"application":"{{elsewhere}}"} }
                """)
            : ConnectedMeta(request));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal("WhatsApp.Connection.WebhookMissing", body.GetProperty("issueCode").GetString());
        Assert.Equal("WhatsApp.Connection.WebhookMissing", body.GetProperty("issues").GetProperty("webhook").GetString());
        Assert.Equal(elsewhere, body.GetProperty("webhookCallbackUrl").GetString());
    }

    [Fact]
    public async Task Confirmed_phone_and_webhook_problems_are_reported_together()
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.Split('/')[^1] switch
        {
            PhoneId => Json($$"""
                {"display_phone_number":"+54 9 351 555 0100","status":"DISCONNECTED",
                 "health_status":{"entities":[{"entity_type":"WABA","id":"{{WabaId}}"}]} }
                """),
            "subscribed_apps" => Json("""{"data":[]}"""),
            _ => ConnectedMeta(request),
        });
        await using var host = Host(meta, metaAppId: AppId);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var publishedResponse = await client.GetAsync(Route, Ct);
        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, publishedResponse.StatusCode);
        var publishedBody = await publishedResponse.ReadJsonAsync();
        Assert.Equal("WhatsApp.Connection.PhoneUnavailable", publishedBody.GetProperty("issueCode").GetString());
        Assert.False(publishedBody.TryGetProperty("issues", out _));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("webhookCallbackUrl").ValueKind);
        Assert.Contains(meta.Paths, path => path.EndsWith("/subscribed_apps", StringComparison.Ordinal));
        Assert.Contains(meta.Paths, path => path.EndsWith("/debug_token", StringComparison.Ordinal));
        Assert.True(body.TryGetProperty("issues", out var issues), $"Expected both row diagnoses. Response: {body}");
        Assert.Equal("WhatsApp.Connection.PhoneUnavailable", issues.GetProperty("number").GetString());
        Assert.Equal("WhatsApp.Connection.WebhookMissing", issues.GetProperty("webhook").GetString());
        await CaptureAsync(publishedResponse, "phone-and-webhook-default");
        await CaptureAsync(response, "phone-and-webhook");
    }

    [Fact]
    public async Task An_incomplete_subscription_page_does_not_confirm_a_missing_webhook()
    {
        using var meta = new MetaStub(request => request.RequestUri!.AbsolutePath.EndsWith("/subscribed_apps", StringComparison.Ordinal)
            ? Json("""{"data":[],"paging":{"next":"https://graph.facebook.com/next?secret=private-cursor"}}""")
            : ConnectedMeta(request));
        await using var host = Host(meta, metaAppId: AppId);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("issues").GetProperty("webhook").ValueKind);
        Assert.DoesNotContain("private-cursor", body.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(meta.Paths, path => path.EndsWith("/next", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_template_is_missing_when_a_language_used_by_the_issuer_is_absent()
    {
        using var meta = new MetaStub(request => request.RequestUri!.Query.Contains("invitacion_acceso", StringComparison.Ordinal)
            ? Json("""{"data":[{"name":"invitacion_acceso","language":"es","status":"APPROVED"}]}""")
            : ConnectedMeta(request));
        await using var host = Host(meta);
        using var client = await OperatorAsync(host, Permissions.Settings.Manage);

        using var response = await client.GetAsync(ExpandedRoute, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadJsonAsync();
        Assert.Equal("degraded", body.GetProperty("state").GetString());
        Assert.Equal(["approved", "missing"], body.GetProperty("templates").EnumerateArray().Select(template => template.GetProperty("status").GetString()));
        await CaptureAsync(response, "template-missing");
    }

    // Cada host lee su propio caché, salvo que la prueba le dé el mismo prefijo a dos: lo que Meta contestó vive cinco minutos.
    private WebApplicationFactory<Program> Host(MetaStub meta, bool configured = true, string? metaAppId = null, string? wabaIdOverride = null,
        string? prefix = null, string? accessToken = null) =>
        factory.WithWebHostBuilder(builder => builder
        .UseSetting("Caching:KeyPrefix", prefix ?? RedisCacheTests.NewPrefix())
        .UseSetting("WhatsApp:PhoneNumberId", configured ? PhoneId : "")
        .UseSetting("WhatsApp:WabaId", configured ? wabaIdOverride ?? WabaId : "")
        .UseSetting("WhatsApp:AccessToken", configured ? accessToken ?? AccessToken : "")
        .UseSetting("WhatsApp:AppSecret", configured ? AppSecret : "")
        .UseSetting("WhatsApp:VerifyToken", configured ? VerifyToken : "")
        .UseSetting("WhatsApp:MetaAppId", metaAppId ?? "")
        .ConfigureTestServices(services => services.AddHttpClient("WhatsAppConnection").ConfigurePrimaryHttpMessageHandler(() => meta)));

    private static async Task CaptureAsync(HttpResponseMessage response, string name)
    {
        var output = Environment.GetEnvironmentVariable("WHATSAPP_CONNECTION_HTTP_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        await File.WriteAllBytesAsync(Path.Combine(output, name + ".json"), await response.Content.ReadAsByteArrayAsync(Ct), Ct);
    }

    private static async Task<HttpClient> OperatorAsync(WebApplicationFactory<Program> host, string permission)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var role = "connection-" + Guid.NewGuid().ToString("N");
        var result = await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [permission], token);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(role + "@example.test").Value, null, false, "Operator", "es", token);
            await users.SetRolesAsync(user.Id, [role], token);
            return Result.Success(user.Id);
        }, CommitPolicy.OnSuccess, Ct);
        Assert.True(result.IsSuccess);
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, result.Value.ToString());
        return client;
    }

    private static HttpResponseMessage ConnectedMeta(HttpRequestMessage request)
    {
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("graph.facebook.com", request.RequestUri!.Host);
        var endpoint = request.RequestUri.AbsolutePath.Split('/')[^1];
        if (endpoint == "debug_token")
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal($"{AppId}|{AppSecret}", request.Headers.Authorization?.Parameter);
            Assert.Equal($"?input_token={AccessToken}", request.RequestUri.Query);
            return ValidToken();
        }
        Assert.Equal(AccessToken, request.Headers.Authorization?.Parameter);
        return endpoint switch
        {
            PhoneId => Json($$"""
                {"display_phone_number":"+54 9 351 555 0100","verified_name":"Integration Business","status":"CONNECTED",
                 "health_status":{"can_send_message":"AVAILABLE","entities":[{"entity_type":"WABA","id":"{{WabaId}}"}]},
                 "webhook_configuration":{"phone_number":"{{OwnWebhook}}?auth=private-callback-query",
                 "whatsapp_business_account":"https://example.test/waba-webhook","application":"https://example.test/app-webhook"} }
                """),
            "subscribed_apps" => Json($$"""{"data":[{"whatsapp_business_api_data":{"id":"{{AppId}}","name":"Integration App"} }]}"""),
            "message_templates" => ApprovedTemplates(request.RequestUri.Query.Contains("codigo_ingreso", StringComparison.Ordinal)
                ? "codigo_ingreso" : "invitacion_acceso"),
            _ => throw new InvalidOperationException("Unexpected Meta route."),
        };
    }

    private static HttpResponseMessage ApprovedTemplates(string name) =>
        Json($$"""{"data":[{"name":"{{name}}","language":"es","status":"APPROVED"},{"name":"{{name}}","language":"en","status":"APPROVED"}]}""");

    private static HttpResponseMessage ValidToken(bool canSend = true)
    {
        const string management = "\"whatsapp_business_management\"";
        const string messaging = "\"whatsapp_business_messaging\"";
        var scopes = canSend ? $"{management},{messaging}" : management;
        return Json($$"""
            {"data":{"is_valid":true,"app_id":"{{AppId}}","application":"Integration App","expires_at":0,"scopes":[{{scopes}}]} }
            """);
    }

    private static HttpResponseMessage ExpiredToken(HttpRequestMessage request)
    {
        Assert.Equal($"{AppId}|{AppSecret}", request.Headers.Authorization?.Parameter);
        return Json($$"""{"data":{"is_valid":false,"app_id":"{{AppId}}","application":"Integration App","expires_at":1710000000} }""");
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class MetaStub(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Paths { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Paths.Enqueue(request.RequestUri!.AbsolutePath);
            return Task.FromResult(respond(request));
        }
    }
}
