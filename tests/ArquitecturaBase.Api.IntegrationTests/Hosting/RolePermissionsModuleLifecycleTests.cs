using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Models.Roles;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

[Collection(ApiTestGroup.Name)]
public sealed class RolePermissionsModuleLifecycleTests(ApiFactory factory)
{
    private const string ModulePermission = "whatsapp.read";
    private const string OtherModulePermission = "whatsapp.send";
    private const string RoleName = "Reviewers";
    private const string ChatReaders = "Chat readers";
    private const string AccountManagers = "Account managers";
    private const string UpdatedName = "Account reviewers";
    private const string Description = "Reviews account settings.";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Editing_a_role_while_a_module_is_disabled_keeps_its_grant_for_reactivation()
    {
        var connection = factory.NewDatabaseConnectionString("role_module_lifecycle");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        try
        {
            Guid roleId;
            Guid editorId;
            long originalRevision;
            await using (var enabled = StartWith(connection, enabled: true))
            {
                await enabled.Services.SeedDatabaseAsync(Ct);
                using var client = enabled.CreateClient();
                var admin = await AdminUsersApi.SignInAsync(factory, client);
                using var created = await admin.SendAsync(HttpMethod.Post, "/api/roles", new
                {
                    name = RoleName,
                    permissions = new[] { Permissions.Roles.Manage, Permissions.Users.Read, ModulePermission },
                });
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
                roleId = (await created.ReadJsonAsync()).GetGuid();
                editorId = await admin.CreateOkAsync(new { email = TestEmails.Unique("reviewer"), roles = new[] { RoleName } });

                var role = await ReadRoleAsync(client, roleId, editorId);
                originalRevision = role.Revision;
                Assert.Contains(ModulePermission, role.Permissions);
                await AssertModuleAccessAsync(client, editorId, enabled: true);
            }

            long changedRevision;
            await using (var disabled = StartWith(connection, enabled: false))
            {
                await disabled.Services.SeedDatabaseAsync(Ct);
                using var client = disabled.CreateClient();
                await AssertModuleAccessAsync(client, editorId, enabled: false);
                var role = await ReadRoleAsync(client, roleId, editorId);
                Assert.Equal(originalRevision, role.Revision);
                // AB-397: the list counts what the editor shows; the grant of the module that is off stays in the detail.
                using var list = await client.SendAsync(HttpMethod.Get, "/api/roles/paged?sort=-permissions&search=" + RoleName, userId: editorId.ToString("D"));
                var listed = Assert.Single((await list.ReadJsonAsync()).GetProperty("items").EnumerateArray());
                Assert.Contains(ModulePermission, role.Permissions);
                Assert.Equal(role.Permissions.Where(code => code != ModulePermission),
                    listed.GetProperty("permissions").EnumerateArray().Select(code => code.GetString()));

                using var metadataUpdate = await UpdateAsync(client, roleId, editorId, UpdatedName, Description,
                    [Permissions.Roles.Manage, Permissions.Users.Read], originalRevision);
                Assert.Equal(HttpStatusCode.NoContent, metadataUpdate.StatusCode);
                var renamed = await ReadRoleAsync(client, roleId, editorId);
                Assert.Equal(UpdatedName, renamed.Name);
                Assert.Equal(Description, renamed.Description);
                Assert.Equal(originalRevision + 1, renamed.Revision);
                Assert.Contains(ModulePermission, renamed.Permissions);

                using var hiddenGrant = await UpdateAsync(client, roleId, editorId, UpdatedName, Description,
                    [Permissions.Roles.Manage, Permissions.Users.Read, OtherModulePermission], renamed.Revision);
                Assert.Equal(HttpStatusCode.BadRequest, hiddenGrant.StatusCode);
                Assert.True((await hiddenGrant.ReadJsonAsync()).GetProperty("errors").TryGetProperty("permissions", out _));

                using var forbidden = await UpdateAsync(client, roleId, editorId, UpdatedName, Description,
                    [Permissions.Roles.Manage, Permissions.Users.Read, Permissions.Settings.Manage], renamed.Revision);
                Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
                Assert.Equal(RoleErrors.PermissionsNotHeldCode, (await forbidden.ReadJsonAsync()).GetProperty("code").GetString());

                using var stale = await UpdateAsync(client, roleId, editorId, RoleName, null,
                    [Permissions.Roles.Manage], originalRevision);
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                Assert.Equal(RoleErrors.RevisionConflictCode, (await stale.ReadJsonAsync()).GetProperty("code").GetString());

                using var permissionsUpdate = await UpdateAsync(client, roleId, editorId, UpdatedName, Description,
                    [Permissions.Roles.Manage], renamed.Revision);
                Assert.Equal(HttpStatusCode.NoContent, permissionsUpdate.StatusCode);
                changedRevision = renamed.Revision + 1;
                Assert.Equal(changedRevision, (await ReadRoleAsync(client, roleId, editorId)).Revision);

                using var unchanged = await UpdateAsync(client, roleId, editorId, UpdatedName, Description,
                    [Permissions.Roles.Manage], changedRevision);
                Assert.Equal(HttpStatusCode.NoContent, unchanged.StatusCode);
                Assert.Equal(changedRevision, (await ReadRoleAsync(client, roleId, editorId)).Revision);

                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var changes = await db.AdministrativeChanges.AsNoTracking()
                    .Where(change => change.TargetId == roleId).ToListAsync(Ct);
                Assert.Equal(4, changes.Count);
                var permissionsChanged = Assert.Single(changes, change => change.Kind == AdministrativeChangeKind.RolePermissionsChanged);
                Assert.Equal(editorId, permissionsChanged.ActorUserId);
                Assert.Empty(permissionsChanged.Added);
                Assert.Equal([Permissions.Users.Read], permissionsChanged.Removed);
            }

            await using var reenabled = StartWith(connection, enabled: true);
            await reenabled.Services.SeedDatabaseAsync(Ct);
            using var restoredClient = reenabled.CreateClient();
            var restored = await ReadRoleAsync(restoredClient, roleId, editorId);
            Assert.Equal(UpdatedName, restored.Name);
            Assert.Equal(Description, restored.Description);
            Assert.Equal(changedRevision, restored.Revision);
            Assert.Equal([Permissions.Roles.Manage, Permissions.Roles.Read, ModulePermission], restored.Permissions);
            await AssertModuleAccessAsync(restoredClient, editorId, enabled: true);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(connection);
        }
    }

    [Fact]
    public async Task Giving_a_role_with_only_permissions_of_a_disabled_module_needs_them_kept()
    {
        // M5: con WhatsApp apagado, un rol con sólo whatsapp.read no es un rol vacío: vuelve a valer al prenderlo.
        var connection = factory.NewDatabaseConnectionString("role_module_delegation");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        try
        {
            Guid managerId;
            await using (var enabled = StartWith(connection, enabled: true))
            {
                await enabled.Services.SeedDatabaseAsync(Ct);
                using var client = enabled.CreateClient();
                var admin = await AdminUsersApi.SignInAsync(factory, client);
                using var chatReaders = await admin.SendAsync(HttpMethod.Post, "/api/roles", new
                {
                    name = ChatReaders,
                    permissions = new[] { ModulePermission },
                });
                Assert.Equal(HttpStatusCode.Created, chatReaders.StatusCode);
                using var managers = await admin.SendAsync(HttpMethod.Post, "/api/roles", new
                {
                    name = AccountManagers,
                    permissions = new[] { Permissions.Users.Manage },
                });
                Assert.Equal(HttpStatusCode.Created, managers.StatusCode);
                managerId = await admin.CreateOkAsync(new { email = TestEmails.Unique("manager"), roles = new[] { AccountManagers } });
            }

            await using var disabled = StartWith(connection, enabled: false);
            await disabled.Services.SeedDatabaseAsync(Ct);
            using var disabledClient = disabled.CreateClient();
            using var created = await disabledClient.SendAsync(HttpMethod.Post, "/api/users",
                JsonContent.Create(new { email = TestEmails.Unique("reader"), roles = new[] { ChatReaders } }),
                userId: managerId.ToString("D"));

            Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
            Assert.Equal(UserErrors.RolesNotHeldCode, (await created.ReadJsonAsync()).GetProperty("code").GetString());
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(connection);
        }
    }

    private WebApplicationFactory<Program> StartWith(string connection, bool enabled) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("ConnectionStrings:appdb", connection)
        .UseSetting("Modules:WhatsApp:Enabled", enabled ? "true" : "false"));

    private static Task<HttpResponseMessage> UpdateAsync(
        HttpClient client, Guid roleId, Guid editorId, string name, string? description, string[] permissions, long expectedRevision) =>
        client.SendAsync(HttpMethod.Put, $"/api/roles/{roleId}",
            JsonContent.Create(new { name, description, permissions, expectedRevision }), userId: editorId.ToString("D"));

    private static async Task<RoleResponse> ReadRoleAsync(HttpClient client, Guid roleId, Guid editorId)
    {
        using var response = await client.SendAsync(HttpMethod.Get, $"/api/roles/{roleId}", userId: editorId.ToString("D"));
        response.EnsureSuccessStatusCode();
        return Assert.IsType<RoleResponse>(await response.Content.ReadFromJsonAsync<RoleResponse>(Ct));
    }

    private static async Task AssertModuleAccessAsync(HttpClient client, Guid editorId, bool enabled)
    {
        var userId = editorId.ToString("D");
        using var catalog = await client.SendAsync(HttpMethod.Get, "/api/permissions", userId: userId);
        catalog.EnsureSuccessStatusCode();
        var groups = (await catalog.ReadJsonAsync()).EnumerateArray();
        var published = groups.SelectMany(group => group.GetProperty("permissions").EnumerateArray());
        Assert.Equal(enabled, HasPermission(published, item => item.GetProperty("code").GetString()));

        using var profile = await client.SendAsync(HttpMethod.Get, "/api/me", userId: userId);
        profile.EnsureSuccessStatusCode();
        Assert.Equal(enabled, HasPermission((await profile.ReadJsonAsync()).GetProperty("permissions").EnumerateArray(),
            item => item.GetString()));

        using var chats = await client.SendAsync(HttpMethod.Get, "/api/whatsapp/chats", userId: userId);
        Assert.Equal(enabled ? HttpStatusCode.OK : HttpStatusCode.NotFound, chats.StatusCode);
    }

    private static bool HasPermission(IEnumerable<JsonElement> values, Func<JsonElement, string?> readCode) =>
        values.Any(value => readCode(value) == ModulePermission);
}
