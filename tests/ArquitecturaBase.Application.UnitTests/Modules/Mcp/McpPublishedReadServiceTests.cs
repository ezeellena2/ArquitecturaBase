using System.Text.Json;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Channels;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Application.Modules.Mcp.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.UnitTests.Modules.Mcp;

public sealed class McpPublishedReadServiceTests
{
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly InMemoryUserAccounts users = new();
    private readonly Grants grants = new();

    [Fact]
    public async Task The_summary_is_unavailable_without_explicit_publication()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Users.Manage];
        var service = Create(new());
        Assert.False(await service.CanAccessAsync(user.Id, "arquitecturabase", Token));
        Assert.Null(await service.ListAsync(user.Id, "arquitecturabase", Token));
        Assert.Null(await service.CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token));
    }

    [Fact]
    public async Task A_confirmed_phone_and_inherited_permission_allow_only_counts_for_non_deleted_accounts()
    {
        var user = users.AddUser(null, phoneNumber: "+12025550123");
        users.AddUser("other@example.org", isActive: false);
        grants.Codes = [Permissions.Users.Manage];
        var service = Create();
        Assert.True(await service.CanAccessAsync(user.Id, "arquitecturabase", Token));
        var list = await service.ListAsync(user.Id, "arquitecturabase", Token);
        Assert.Equal("user_summary", Assert.Single(list!.Value.GetProperty("tools").EnumerateArray()).GetProperty("name").GetString());
        var call = await service.CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token);
        Assert.Equal("""{"activeCount":1,"inactiveCount":1}""", call!.Value.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Unknown_inactive_and_unconfirmed_accounts_cannot_access_the_summary()
    {
        var inactive = users.AddUser("inactive@example.org", isActive: false);
        var pending = users.AddUser("pending@example.org");
        await users.SetEmailAsync(pending.Id, Email.Create(pending.Email!).Value, false, Token);
        grants.Codes = [Permissions.Users.Read];
        var service = Create();
        foreach (var id in new[] { inactive.Id, pending.Id, Guid.CreateVersion7() })
        {
            Assert.Null(await service.ListAsync(id, "arquitecturabase", Token));
            Assert.Null(await service.CallAsync(id, "arquitecturabase", "user_summary", Empty, Token));
        }
    }

    [Fact]
    public async Task Managing_connections_does_not_grant_access_to_user_counts()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [McpPermissions.Manage];
        var service = Create();
        Assert.Null(await service.ListAsync(user.Id, "arquitecturabase", Token));
        Assert.Null(await service.CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token));
    }

    [Theory]
    [InlineData("arquitecturabase", "user_summary", "[]")]
    [InlineData("arquitecturabase", "user_summary", "null")]
    [InlineData("arquitecturabase", "items", "{}")]
    [InlineData("arquitecturabase", "user_summary", """{"filter":"*"}""")]
    [InlineData("other", "user_summary", "{}")]
    public async Task A_caller_cannot_switch_resources_or_supply_arguments(string resource, string tool, string arguments)
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Users.Read];
        Assert.Null(await Create().CallAsync(user.Id, resource, tool, JsonSerializer.Deserialize<JsonElement>(arguments), Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revocation_or_deactivation_during_a_read_withholds_the_result(bool deactivate)
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Users.Read];
        grants.AfterRead = async () =>
        {
            if (deactivate)
                await users.SetActiveAsync(user.Id, false, Token);
            else
                grants.Codes = [];
        };
        Assert.Null(await Create().CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token));
    }

    private McpPublishedReadService Create(McpPublishedSettings? settings = null) =>
        new(users, grants, new PermissionCatalog([new McpPermissionCatalogSource()]), Options.Create(new McpSettings
        {
            Published = settings ?? new()
            {
                UserSummary = true,
            },
        }));

    private sealed class Grants : IPermissionReader
    {
        public IReadOnlyCollection<string> Codes { get; set; } = [];
        public Func<Task>? AfterRead { get; set; }

        public async Task<IReadOnlyCollection<string>> ListPermissionsForUserAsync(Guid userId, CancellationToken cancellationToken)
        {
            var codes = Codes;
            if (AfterRead is not null)
                await AfterRead();
            return codes;
        }

        public Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>> ListPermissionsForUsersAsync(
            IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
