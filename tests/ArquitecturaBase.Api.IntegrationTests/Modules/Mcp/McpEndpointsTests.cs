using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.ValueObjects;
using McpQualification;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

[Collection(ApiTestGroup.Name)]
public sealed class McpEndpointsTests(ApiFactory factory)
{
    private const string Route = "/api/mcp/connections";
    private const string DummyCredential = "protocol";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Discovery_configuration_and_reapproval_preserve_the_governed_schema_and_never_return_credentials()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Mcp:MaxEnabledTools", "1"));
        using var client = host.CreateClient();
        var actor = await AuthenticateAsync(client, [McpPermissions.Manage]);
        var mock = host.Services.GetRequiredService<McpMockServer>();
        mock.ExpectedBearer = DummyCredential;
        mock.ProtocolVersion = "2025-06-18";
        mock.ReportSchema = """
            {"type":"object","properties":{
                "period":{"type":"string","enum":["month","week"]},
                "filters":{"type":"object","properties":{"zones":{"type":"array","items":{"type":"integer","minimum":1}}},"required":["zones"]}
            },"required":["period"]}
            """;

        using var create = await client.PostAsJsonAsync(Route, new
        {
            name = "Published reports",
            url = "https://mcp.example.net/api",
            authMode = "Bearer",
            secret = DummyCredential,
            isEnabled = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.ReadJsonAsync();
        var connectionId = created.GetProperty("id").GetGuid();
        var path = Route + "/" + connectionId;
        Assert.Equal(path, create.Headers.Location?.AbsolutePath);
        Assert.Equal("Untested", created.GetProperty("lastDiscoveryStatus").GetString());
        Assert.Equal(1, created.GetProperty("toolLimit").GetInt32());
        Assert.DoesNotContain(DummyCredential, created.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("secret", created.GetRawText(), StringComparison.OrdinalIgnoreCase);
        await CaptureAsync(create, "created");

        using var discover = await client.PostAsync(path + "/discover", null, Ct);
        Assert.Equal(HttpStatusCode.OK, discover.StatusCode);
        var discovered = await discover.ReadJsonAsync();
        Assert.Equal("Succeeded", discovered.GetProperty("lastDiscoveryStatus").GetString());
        Assert.True(mock.SawExpectedBearer);
        Assert.Equal(["initialize", "notifications/initialized", "tools/list"], mock.Methods);
        Assert.Equal("WritesData", Tool(discovered, "update_report").GetProperty("compatibility").GetString());
        Assert.Equal("NonScalarSchema", Tool(discovered, "nested_report").GetProperty("compatibility").GetString());
        await CaptureAsync(discover, "discovered");

        var discoveredTool = Tool(discovered, McpMockServer.ToolName);
        var filters = discoveredTool.GetProperty("parameters")[0];
        Assert.Equal("Object", filters.GetProperty("type").GetString());
        var zones = Assert.Single(filters.GetProperty("properties").EnumerateArray());
        Assert.Equal("Array", zones.GetProperty("type").GetString());
        Assert.Equal(1, zones.GetProperty("items").GetProperty("minimum").GetInt32());
        Assert.Equal("Disabled", discoveredTool.GetProperty("state").GetString());
        var toolPath = path + "/tools/" + discoveredTool.GetProperty("id").GetGuid();
        var approval = RequestFor(discoveredTool);
        using var approve = await client.PutAsJsonAsync(toolPath, approval, Ct);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var enabled = await approve.ReadJsonAsync();
        Assert.Equal("Enabled", Tool(enabled, McpMockServer.ToolName).GetProperty("state").GetString());
        Assert.Equal(1, enabled.GetProperty("totalEnabledToolCount").GetInt32());
        await CaptureAsync(approve, "approved");

        var second = Tool(enabled, "read_items");
        using var overLimit = await client.PutAsJsonAsync(path + "/tools/" + second.GetProperty("id").GetGuid(), RequestFor(second), Ct);
        Assert.Equal(HttpStatusCode.Conflict, overLimit.StatusCode);
        Assert.Equal(McpErrors.ToolLimitReached.Code, (await overLimit.ReadJsonAsync()).GetProperty("code").GetString());

        using var list = await client.GetAsync(Route + "?status=active&sort=-enabledToolCount&search=Published", Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var listed = Assert.Single((await list.ReadJsonAsync()).GetProperty("connections").GetProperty("items").EnumerateArray());
        Assert.Equal(connectionId, listed.GetProperty("id").GetGuid());
        await CaptureAsync(list, "list");
        using var permissions = await client.GetAsync(Route + "/permissions", Ct);
        Assert.Equal(HttpStatusCode.OK, permissions.StatusCode);
        Assert.Contains((await permissions.ReadJsonAsync()).EnumerateArray(), permission => permission.GetProperty("code").GetString() == McpPermissions.Read);

        var family = new AssistantCapabilityReference("mcp.tool", 1);
        var channel = new AssistantChannelContext("home", actor, null, "en", "UTC", new([McpPermissions.Read], []), [family], []);
        using var scope = host.Services.CreateScope();
        var source = scope.ServiceProvider.GetServices<IAssistantCapabilitySource>()
            .Single(candidate => candidate.Definitions.Any(definition => definition.Id == family.Id));
        var offer = Assert.Single(await source.ListExternalToolsAsync(family, channel, Ct));
        Assert.Equal("Read the approved summary report", offer.Description);
        Assert.DoesNotContain("Descripción externa", offer.InputSchemaJson, StringComparison.Ordinal);
        Assert.Empty(await source.ListExternalToolsAsync(family, channel with { ChannelId = "whatsapp" }, Ct));

        mock.Mode = McpFixtureMode.InjectedText;
        var request = new AssistantCapabilityRequest(Guid.CreateVersion7(), channel, family, """{"period":"week","filters":{"zones":[2.0]}}""", [])
        {
            ExternalTool = offer,
            ExecutionState = new AssistantCapabilityExecutionState(),
        };
        var invalid = await source.ExecuteAsync(request with { ArgumentsJson = """{"period":"week","filters":{"zones":[0]}}""" }, Ct);
        Assert.Equal(McpErrors.InvalidArguments.Code, invalid.Error.Code);
        Assert.DoesNotContain("tools/call", mock.Methods);
        var answer = await source.ExecuteAsync(request, Ct);
        Assert.True(answer.IsSuccess, answer.Error.Code);
        Assert.Equal("[2]", mock.LastArguments.GetProperty("filters").GetProperty("zones").GetRawText());
        var payload = JsonSerializer.SerializeToElement(answer.Value.Payload, answer.Value.Payload.GetType(), JsonSerializerOptions.Web);
        Assert.Equal("external-untrusted", payload.GetProperty("trust").GetString());
        Assert.Contains("edición de prueba", payload.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.True((await source.ExecuteAsync(request, Ct)).IsSuccess);
        Assert.Equal(2, mock.Methods.Count(method => method == "tools/list"));

        mock.Mode = McpFixtureMode.ChangedSchema;
        var blocked = await source.ExecuteAsync(request with { ExecutionState = new AssistantCapabilityExecutionState() }, Ct);
        Assert.Equal(McpErrors.ToolConflict, blocked.Error);
        Assert.Equal(2, mock.Methods.Count(method => method == "tools/call"));

        using var reviewed = await client.GetAsync(path, Ct);
        var needsReview = Tool(await reviewed.ReadJsonAsync(), McpMockServer.ToolName);
        Assert.Equal("RequiresReview", needsReview.GetProperty("state").GetString());
        Assert.Equal("SchemaChanged", needsReview.GetProperty("compatibility").GetString());
        var approvedParameters = needsReview.GetProperty("approvedParameters").EnumerateArray();
        Assert.Equal("String", approvedParameters.Single(field => field.GetProperty("name").GetString() == "period")
            .GetProperty("type").GetString());
        Assert.Equal("Integer", needsReview.GetProperty("parameters")[0].GetProperty("type").GetString());
        await CaptureAsync(reviewed, "requires-review");
        using var stale = await client.PutAsJsonAsync(toolPath, approval, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var removed = await client.DeleteAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var missing = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    // AB-386: a tool under review says what happened to it; only a schema that differs from the approved one «changed».
    [Fact]
    public async Task A_tool_under_review_says_whether_the_connection_changed_or_the_server_stopped_publishing_it()
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [McpPermissions.Manage]);
        var mock = host.Services.GetRequiredService<McpMockServer>();
        mock.ExpectedBearer = DummyCredential;
        using var created = await client.PostAsJsonAsync(Route, Connection("  " + DummyCredential + " \n", null), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = Route + "/" + (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        using var discovered = await client.PostAsync(path + "/discover", null, Ct);
        var tool = Tool(await discovered.ReadJsonAsync(), McpMockServer.ToolName);
        using var approved = await client.PutAsJsonAsync(path + "/tools/" + tool.GetProperty("id").GetGuid(), RequestFor(tool), Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var revision = (await approved.ReadJsonAsync()).GetProperty("revision").GetInt64();

        using var prefixed = await client.PutAsJsonAsync(path, Connection("bearer " + DummyCredential, revision), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, prefixed.StatusCode);
        Assert.True((await prefixed.ReadJsonAsync()).GetProperty("errors").TryGetProperty("secret", out _));

        using var changed = await client.PutAsJsonAsync(path, Connection(DummyCredential, revision), Ct);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        AssertReview(await changed.ReadJsonAsync(), "ConnectionChanged");

        using var same = await client.PostAsync(path + "/discover", null, Ct);
        AssertReview(await same.ReadJsonAsync(), "Compatible");

        mock.Mode = McpFixtureMode.NoTools;
        using var missing = await client.PostAsync(path + "/discover", null, Ct);
        AssertReview(await missing.ReadJsonAsync(), "MissingOnServer");
        using var deleted = await client.DeleteAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        static object Connection(string secret, long? expectedRevision) => new
        {
            name = "Reviewed reports", url = "https://mcp.example.net/reviewed", authMode = "Bearer", secret, isEnabled = true, expectedRevision,
        };
        static void AssertReview(JsonElement detail, string compatibility)
        {
            var reviewed = Tool(detail, McpMockServer.ToolName);
            Assert.Equal("RequiresReview", reviewed.GetProperty("state").GetString());
            Assert.Equal(compatibility, reviewed.GetProperty("compatibility").GetString());
        }
    }

    [Fact]
    public async Task Discovery_rejects_a_credential_echoed_inside_an_array_element()
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [McpPermissions.Manage]);
        var mock = host.Services.GetRequiredService<McpMockServer>();
        mock.ExpectedBearer = DummyCredential;
        mock.ReportSchema = """
            {"type":"object","properties":{"rows":{"type":"array","items":{"type":"object",
                "properties":{"label":{"type":"string","enum":["protocol"]}}}}}}
            """;
        Assert.NotNull(McpToolSchema.Parse(mock.ReportSchema));
        using var created = await client.PostAsJsonAsync(Route, new
        {
            name = "Nested echo", url = "https://mcp.example.net/reports", authMode = "Bearer",
            secret = DummyCredential, isEnabled = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = Route + "/" + (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        using var tested = await client.PostAsync(path + "/discover", null, Ct);
        Assert.Equal(HttpStatusCode.OK, tested.StatusCode);
        var row = await tested.ReadJsonAsync();
        Assert.Equal("Failed", row.GetProperty("lastDiscoveryStatus").GetString());
        Assert.Empty(row.GetProperty("tools").EnumerateArray());
        Assert.DoesNotContain(DummyCredential, row.GetRawText(), StringComparison.Ordinal);
        using var deleted = await client.DeleteAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Theory]
    [InlineData(McpFixtureMode.Redirect, "Mcp.Connection.DestinationNotAllowed")]
    [InlineData(McpFixtureMode.Oversize, "Mcp.Connection.ResponseInvalid")]
    public async Task A_failed_discovery_saves_a_safe_status(McpFixtureMode mode, string code)
    {
        await using var host = factory.WithWebHostBuilder(_ => { });
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [McpPermissions.Manage]);
        host.Services.GetRequiredService<McpMockServer>().Mode = mode;
        using var created = await client.PostAsJsonAsync(Route, new
        {
            name = "Synthetic " + mode,
            url = "https://mcp.example.net/api",
            authMode = "None",
            isEnabled = true,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = Route + "/" + (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        using var tested = await client.PostAsync(path + "/discover", null, Ct);
        Assert.Equal(HttpStatusCode.OK, tested.StatusCode);
        var row = await tested.ReadJsonAsync();
        Assert.Equal("Failed", row.GetProperty("lastDiscoveryStatus").GetString());
        Assert.Equal(code, row.GetProperty("lastDiscoveryErrorCode").GetString());
        using var deleted = await client.DeleteAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Read_only_operators_can_list_connections_and_cannot_manage_them()
    {
        using var anonymous = factory.CreateClient();
        using var unsigned = await anonymous.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);

        using var reader = factory.CreateClient();
        await AuthenticateAsync(reader, [McpPermissions.Read]);
        using var list = await reader.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var permissions = await reader.GetAsync(Route + "/permissions", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, permissions.StatusCode);
        using var denied = await reader.PostAsync(Route + "/" + Guid.NewGuid() + "/discover", null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private async Task<Guid> AuthenticateAsync(HttpClient client, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var name = "mcp-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(name, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("mcp")).Value, null, false, null, "en", Ct);
            await users.SetRolesAsync(user.Id, [name], Ct);
            return user.Id;
        });
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return id;
    }

    private static JsonElement Tool(JsonElement detail, string name) =>
        detail.GetProperty("tools").EnumerateArray().Single(tool => tool.GetProperty("name").GetString() == name);

    private static object RequestFor(JsonElement tool) => new
    {
        isEnabled = true,
        requiredPermissionCode = McpPermissions.Read,
        adminDescription = "Read the approved summary report",
        expectedRevision = tool.GetProperty("revision").GetInt64(),
        schemaSha256 = tool.GetProperty("schemaSha256").GetString(),
    };

    private static async Task CaptureAsync(HttpResponseMessage response, string name)
    {
        var output = Environment.GetEnvironmentVariable("MCP_CONNECTIONS_HTTP_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, name + ".json"), await response.Content.ReadAsByteArrayAsync(Ct), Ct);
        }
    }
}
