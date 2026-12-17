using System.Text.Json;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Application.Modules.Mcp.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.UnitTests.Modules.Mcp;

public sealed class McpPublishedReadServiceTests : IAsyncDisposable
{
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly InMemoryUserAccounts users = new();
    private readonly Grants grants = new();
    private readonly Management management = new();

    public ValueTask DisposeAsync() => management.DisposeAsync();

    [Fact]
    public async Task Neither_resource_is_available_without_explicit_publication()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Users.Manage, Permissions.Roles.Manage];
        var service = Create(new());
        Assert.False(await service.CanAccessAsync(user.Id, "arquitecturabase", Token));
        Assert.False(await service.CanAccessAsync(user.Id, "gestion", Token));
        Assert.Null(await service.CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token));
        Assert.Null(await service.CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Equal(0, management.Opens);
    }

    [Fact]
    public async Task A_confirmed_phone_and_inherited_permission_allow_only_counts_for_non_deleted_accounts()
    {
        var user = users.AddUser(null, phoneNumber: "+12025550123");
        users.AddUser("other@example.org", isActive: false);
        grants.Codes = [Permissions.Users.Manage];
        var service = Create();
        Assert.True(await service.CanAccessAsync(user.Id, "arquitecturabase", Token));
        Assert.Equal("user_summary", Assert.Single(await service.ListAsync(user.Id, "arquitecturabase", Token)).Name);
        Assert.Equal("""{"activeCount":1,"inactiveCount":1}""", await service.CallAsync(user.Id, "arquitecturabase", "user_summary", Empty, Token));
        Assert.Equal(0, management.Opens);
    }

    [Fact]
    public async Task Unknown_inactive_and_unconfirmed_accounts_cannot_access_either_resource()
    {
        var inactive = users.AddUser("inactive@example.org", isActive: false);
        var pending = users.AddUser("pending@example.org");
        await users.SetEmailAsync(pending.Id, Email.Create(pending.Email!).Value, false, Token);
        grants.Codes = [Permissions.Users.Read, Permissions.Roles.Read];
        var service = Create();
        foreach (var id in new[] { inactive.Id, pending.Id, Guid.CreateVersion7() })
        {
            Assert.Empty(await service.ListAsync(id, "arquitecturabase", Token));
            Assert.False(await service.CanAccessAsync(id, "gestion", Token));
            Assert.Null(await service.CallAsync(id, "gestion", "items", Empty, Token));
        }
        Assert.Equal(0, management.Opens);
    }

    [Fact]
    public async Task Management_lists_only_granted_projections_and_does_not_trust_prior_access()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Manage, "removed.read"];
        var service = Create();
        Assert.Equal("items", Assert.Single(await service.ListAsync(user.Id, "gestion", Token)).Name);
        Assert.Null(await service.CallAsync(user.Id, "gestion", "other", Empty, Token));
        Assert.Null(await service.CallAsync(user.Id, "gestion", "removed", Empty, Token));
        grants.Codes = [];
        Assert.Null(await service.CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Empty(await service.ListAsync(user.Id, "gestion", Token));
        Assert.Equal(0, management.Opens);
    }

    [Theory]
    [InlineData("gestion", "items", """{"select":"private"}""")]
    [InlineData("gestion", "items", "[]")]
    [InlineData("gestion", "items", "null")]
    [InlineData("gestion", "user_summary", "{}")]
    [InlineData("arquitecturabase", "items", "{}")]
    [InlineData("arquitecturabase", "user_summary", """{"filter":"*"}""")]
    [InlineData("other", "items", "{}")]
    public async Task A_caller_cannot_switch_resources_or_supply_arguments(string resource, string tool, string arguments)
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Read, Permissions.Users.Read];
        Assert.Null(await Create().CallAsync(user.Id, resource, tool, JsonSerializer.Deserialize<JsonElement>(arguments), Token));
        Assert.Equal(0, management.Opens);
    }

    [Fact]
    public async Task Invalid_and_ambiguous_management_definitions_are_excluded_before_filtering_by_permission()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Read];
        McpPublishedSettings settings = new()
        {
            Management = [
                Read("items"), Read("items", Permissions.Users.Read),
                Read("invalid column"), Read("empty") with { Columns = [] },
                Read("wildcard") with { Columns = ["*"] },
                Read("duplicate") with { Columns = ["Id", "id"] },
                Read("sql") with { Entity = "SELECT id FROM Items" },
                Read("valid"),
            ],
        };
        var service = Create(settings);
        Assert.Equal("valid", Assert.Single(await service.ListAsync(user.Id, "gestion", Token)).Name);
        Assert.Null(await service.CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Equal(0, management.Opens);
    }

    [Fact]
    public async Task A_read_uses_the_approved_entity_and_columns_once_and_closes_the_session()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Read];
        Assert.Equal(Management.Output, await Create().CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Equal("Items", management.Read!.Entity);
        Assert.Equal(["Id", "Name"], management.Read.Columns);
        Assert.Equal(1, management.Opens);
        Assert.Equal(1, management.Calls);
        Assert.True(management.Closed);
    }

    [Fact]
    public async Task Losing_the_permission_during_initialization_prevents_the_data_call()
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Read];
        management.OnOpen = () => grants.Codes = [];
        Assert.Null(await Create().CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Equal(0, management.Calls);
        Assert.True(management.Closed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Revocation_or_deactivation_during_a_read_withholds_the_result(bool deactivate)
    {
        var user = users.AddUser("reader@example.org");
        grants.Codes = [Permissions.Roles.Read];
        management.OnRead = async () =>
        {
            if (deactivate)
                await users.SetActiveAsync(user.Id, false, Token);
            else
                grants.Codes = [];
        };
        Assert.Null(await Create().CallAsync(user.Id, "gestion", "items", Empty, Token));
        Assert.Equal(1, management.Calls);
        Assert.True(management.Closed);
    }

    private static McpManagementRead Read(string name, string permission = Permissions.Roles.Read) =>
        new() { Name = name, Entity = "Items", Columns = ["Id", "Name"], Permission = permission };

    private McpPublishedReadService Create(McpPublishedSettings? settings = null) =>
        new(users, grants, new PermissionCatalog([]), management, Options.Create(new McpSettings
        {
            Published = settings ?? new()
            {
                UserSummary = true,
                Management = [Read("items"), Read("other", Permissions.Users.Read), Read("removed", "removed.read")],
            },
        }));

    private sealed class Grants : IPermissionReader
    {
        public IReadOnlyCollection<string> Codes { get; set; } = [];
        public Task<IReadOnlyCollection<string>> ListPermissionsForUserAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(Codes);

        public Task<IReadOnlyDictionary<Guid, IReadOnlyCollection<string>>> ListPermissionsForUsersAsync(
            IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Management : IMcpManagementClient, IMcpManagementSession
    {
        public const string Output = """{"rows":[],"hasMore":false}""";
        public int Opens { get; private set; }
        public int Calls { get; private set; }
        public bool Closed { get; private set; }
        public McpManagementRead? Read { get; private set; }
        public Action? OnOpen { get; set; }
        public Func<Task>? OnRead { get; set; }

        public Task<IMcpManagementSession?> OpenAsync(CancellationToken cancellationToken)
        {
            Opens++;
            OnOpen?.Invoke();
            return Task.FromResult<IMcpManagementSession?>(this);
        }

        public async Task<string?> ReadAsync(McpManagementRead read, CancellationToken cancellationToken)
        {
            Calls++;
            Read = read;
            if (OnRead is not null)
                await OnRead();
            return Output;
        }

        public ValueTask DisposeAsync()
        {
            Closed = true;
            return ValueTask.CompletedTask;
        }
    }
}
