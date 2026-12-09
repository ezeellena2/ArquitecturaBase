using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// Configuración › Soporte (JT31, JT37, SO33): GET and PUT api/helpdesk/settings require settings.manage, answer 404 when
/// the module is off, return defaults before the first save, save with revision and 409 on stale revision, and answer 400
/// on out-of-range, missing or unknown fields.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskSettingsEndpointsTests(ApiFactory factory)
{
    private const string Route = "/api/helpdesk/settings";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_session_both_routes_answer_401_and_without_settings_manage_403()
    {
        using var anonymous = factory.CreateClient();
        using var anonymousGet = await anonymous.GetAsync(Route, Ct);
        using var anonymousPut = await anonymous.PutAsJsonAsync(Route, Body(0), Ct);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (anonymousGet.StatusCode, anonymousPut.StatusCode));

        using var helpdeskOnly = await PersonAsync(factory, [HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll]);
        using var forbiddenGet = await helpdeskOnly.GetAsync(Route, Ct);
        using var forbiddenPut = await helpdeskOnly.PutAsJsonAsync(Route, Body(0), Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (forbiddenGet.StatusCode, forbiddenPut.StatusCode));
    }

    [Fact]
    public async Task With_the_module_off_both_routes_answer_404()
    {
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        using var admin = await PersonAsync(off, [Permissions.Settings.Manage]);

        using var get = await admin.GetAsync(Route, Ct);
        using var put = await admin.PutAsJsonAsync(Route, Body(0), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (get.StatusCode, put.StatusCode));
    }

    [Fact]
    public async Task Settings_read_defaults_save_with_revision_conflict_when_stale_and_validate_fields()
    {
        try
        {
            await ResetAsync();
            using var admin = await PersonAsync(factory, [Permissions.Settings.Manage]);

            using var initial = await admin.GetAsync(Route, Ct);
            await ResponseContractCapture.WriteAsync(initial, "helpdesk-settings", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
            Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
            Assert.Equal((100, 5, 90, 7, 0L), Read(await initial.ReadJsonAsync()));

            using var saved = await admin.PutAsJsonAsync(Route, Body(0, maxVideoMiB: 50, maxRecordingMinutes: 3, closedRequestRetentionDays: 180, confirmationDays: 14), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Assert.Equal((50, 3, 180, 14, 1L), Read(await saved.ReadJsonAsync()));

            using var readBack = await admin.GetAsync(Route, Ct);
            Assert.Equal((50, 3, 180, 14, 1L), Read(await readBack.ReadJsonAsync()));

            using var stale = await admin.PutAsJsonAsync(Route, Body(0, maxVideoMiB: 80), Ct);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal(HelpdeskSettingsErrors.RevisionConflict.Code, (await stale.ReadJsonAsync()).GetProperty("code").GetString());

            using var outOfRange = await admin.PutAsJsonAsync(Route, Body(1, maxVideoMiB: 101, maxRecordingMinutes: 0, closedRequestRetentionDays: 3651, confirmationDays: 91), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, outOfRange.StatusCode);
            var errors = (await outOfRange.ReadJsonAsync()).GetProperty("errors");
            Assert.True(errors.TryGetProperty("maxVideoMiB", out _));
            Assert.True(errors.TryGetProperty("maxRecordingMinutes", out _));
            Assert.True(errors.TryGetProperty("closedRequestRetentionDays", out _));
            Assert.True(errors.TryGetProperty("confirmationDays", out _));

            using var withoutDays = await admin.PutAsJsonAsync(Route,
                new { expectedRevision = 1, maxVideoMiB = 50, maxRecordingMinutes = 3, closedRequestRetentionDays = 180 }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, withoutDays.StatusCode);
            Assert.True((await withoutDays.ReadJsonAsync()).GetProperty("errors").TryGetProperty("confirmationDays", out _));

            using var unknown = await admin.PutAsJsonAsync(Route,
                new { expectedRevision = 1, maxVideoMiB = 50, maxRecordingMinutes = 3, closedRequestRetentionDays = 180, confirmationDays = 14, extra = 1 }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task Settings_are_shared_by_hosts_and_only_a_successful_write_discards_the_snapshot()
    {
        var prefix = $"helpdesk-settings-tests:{Guid.CreateVersion7():N}";
        await using var first = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await using var second = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await ResetAsync();
        try
        {
            using var writer = await PersonAsync(first, [Permissions.Settings.Manage]);
            using var reader = await PersonAsync(second, [Permissions.Settings.Manage]);
            using var warm = await writer.GetAsync(Route, Ct);
            Assert.Equal((100, 5, 90, 7, 0L), Read(await warm.ReadJsonAsync()));
            using var conflict = await writer.PutAsJsonAsync(Route, Body(1, maxVideoMiB: 45), Ct);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

            using (var sql = factory.CaptureSqlCommands())
            {
                using var cached = await reader.GetAsync(Route, Ct);
                Assert.Equal((100, 5, 90, 7, 0L), Read(await cached.ReadJsonAsync()));
                sql.AssertDoesNotTouchTable("HelpdeskSettings");
            }

            using var saved = await writer.PutAsJsonAsync(Route, Body(0, maxVideoMiB: 45), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            using var refreshed = await reader.GetAsync(Route, Ct);
            Assert.Equal((45, 5, 90, 7, 1L), Read(await refreshed.ReadJsonAsync()));
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task Redis_unavailable_keeps_committed_settings_and_reads_them_from_postgres()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString()));
        await ResetAsync();
        try
        {
            using var admin = await PersonAsync(api, [Permissions.Settings.Manage]);
            using var warm = await admin.GetAsync(Route, Ct);
            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            await redis.StopAsync(Ct);

            using var saved = await admin.PutAsJsonAsync(Route, Body(0, maxVideoMiB: 48), Ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            using var fallback = await admin.GetAsync(Route, Ct);
            Assert.Equal((48, 5, 90, 7, 1L), Read(await fallback.ReadJsonAsync()));
        }
        finally
        {
            await ResetAsync();
        }
    }

    [Fact]
    public async Task The_openapi_document_declares_the_settings_routes()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var path = document.GetProperty("paths").GetProperty(Route);

        var get = path.GetProperty("get").GetProperty("responses");
        Assert.Equal("#/components/schemas/HelpdeskSettingsResponse", Schema(get.GetProperty("200")));
        var put = path.GetProperty("put").GetProperty("responses");
        Assert.Equal("#/components/schemas/HelpdeskSettingsResponse", Schema(put.GetProperty("200")));
        Assert.True(put.TryGetProperty("400", out _));
        Assert.True(put.TryGetProperty("409", out _));
    }

    private static string? Schema(JsonElement response) =>
        response.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();

    private static object Body(long expectedRevision, int maxVideoMiB = 100, int maxRecordingMinutes = 5, int closedRequestRetentionDays = 90,
        int confirmationDays = 7) =>
        new { expectedRevision, maxVideoMiB, maxRecordingMinutes, closedRequestRetentionDays, confirmationDays };

    private static (int MaxVideoMiB, int MaxRecordingMinutes, int ClosedRequestRetentionDays, int ConfirmationDays, long Revision) Read(JsonElement json) =>
        (json.GetProperty("maxVideoMiB").GetInt32(),
            json.GetProperty("maxRecordingMinutes").GetInt32(),
            json.GetProperty("closedRequestRetentionDays").GetInt32(),
            json.GetProperty("confirmationDays").GetInt32(),
            json.GetProperty("revision").GetInt64());

    private async Task<HttpClient> PersonAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var email = TestEmails.Unique("helpdesk-settings");
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-settings-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return client;
    }

    private async Task ResetAsync()
    {
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var stored = await db.Set<HelpdeskSettings>().SingleOrDefaultAsync(x => x.Id == HelpdeskSettings.SingletonId, Ct);
            if (stored is not null) db.Remove(stored);
        });
        await factory.ExecuteScopeAsync(services => services.GetRequiredService<IHelpdeskSettingsCache>().InvalidateAsync());
    }
}
