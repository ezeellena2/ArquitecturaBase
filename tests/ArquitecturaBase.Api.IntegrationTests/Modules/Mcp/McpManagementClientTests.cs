using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

public sealed class McpManagementClientTests
{
    private static readonly string[] Names = ["describe_entities", "read_records", "aggregate_records", "delete_record"];
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_private_client_disables_redirection_cookies_and_proxies()
    {
        using var handler = McpManagementClient.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
        Assert.Null(handler.ActivityHeadersPropagator);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public async Task Discovery_preserves_native_schemas_and_excludes_writes()
    {
        using var server = new Server();
        var client = new McpManagementClient(server, Options.Create(new McpSettings()), new FakeTimeProvider());
        await using var session = await client.OpenAsync(Token);
        Assert.NotNull(session);
        var catalog = await session.ListAsync(Token);
        var tools = catalog!.Value.GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(Names[..3], tools.Select(tool => tool.GetProperty("name").GetString()));
        Assert.All(tools, tool => Assert.Equal("object", tool.GetProperty("inputSchema").GetProperty("type").GetString()));
        Assert.Null(await session.CallAsync("delete_record", JsonSerializer.SerializeToElement(new { }), Token));
        Assert.DoesNotContain("tools/call", server.Methods);
    }

    [Fact]
    public async Task A_large_native_catalog_reaches_the_consumer_intact()
    {
        using var server = new Server
        {
            Data = JsonSerializer.Serialize(Enumerable.Range(0, 4000).Select(index =>
                new { name = $"dbo_Entity_{index}", description = new string('a', 80) })),
        };
        Assert.True(server.Data.Length > McpResponseReader.MaximumBytes);
        var client = new McpManagementClient(server, Options.Create(new McpSettings()), new FakeTimeProvider());
        await using var session = await client.OpenAsync(Token);
        Assert.NotNull(session);
        var result = await session.CallAsync("describe_entities", JsonSerializer.SerializeToElement(new { }), Token);
        Assert.Equal(server.Data, result?.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Native_filters_page_size_and_cursor_are_preserved()
    {
        using var server = new Server
        {
            Data = JsonSerializer.Serialize(new { status = "success", entity = "Items",
                result = new { value = Enumerable.Range(1, 35).Select(id => new { Id = id }), after = "cursor" } }),
        };
        Assert.Equal(server.Data, await ReadAsync(server));
        Assert.Equal(["initialize", "notifications/initialized", "tools/call", "DELETE"], server.Methods);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.Redirect)]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    public async Task An_error_is_not_retried_or_forwarded(bool toolError, HttpStatusCode status)
    {
        using var server = new Server { ToolError = toolError, Status = status };
        Assert.Null(await ReadAsync(server));
        Assert.Single(server.Methods, method => method == "tools/call");
    }

    [Fact]
    public async Task Invalid_protocol_does_not_become_a_session_header_on_cleanup()
    {
        using var server = new Server { Protocol = "invalid\nversion" };
        var client = new McpManagementClient(server, Options.Create(new McpSettings()), new FakeTimeProvider());
        await using var session = await client.OpenAsync(Token);
        Assert.Null(session);
        Assert.Equal(["initialize"], server.Methods);
    }

    private static async Task<string?> ReadAsync(Server server)
    {
        var client = new McpManagementClient(server, Options.Create(new McpSettings()), new FakeTimeProvider());
        await using var session = await client.OpenAsync(Token);
        Assert.NotNull(session);
        var reply = await session.CallAsync("read_records", JsonSerializer.SerializeToElement(new
        {
            entity = "Items", select = "Id,Name", first = 35, filter = "Id gt 0",
        }), Token);
        return reply?.GetProperty("content")[0].GetProperty("text").GetString();
    }

    internal sealed class Server : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Methods { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public bool ToolError { get; init; }
        public string Protocol { get; init; } = "2025-11-25";
        public string Data { get; init; } =
            """{"status":"success","entity":"Items","message":"private","result":{"value":[{"Id":1,"Name":"One"}],"after":"private"}}""";

        public HttpClient CreateClient(string name)
        {
            Assert.Equal(McpInfrastructureRegistration.ManagementClientName, name);
            return new HttpClient(this, disposeHandler: false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(new Uri("http://127.0.0.1:8090/mcp"), request.RequestUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("X-MS-API-ROLE"));
            if (request.Headers.Contains("Mcp-Session-Id") || request.Method == HttpMethod.Delete)
            {
                Assert.Equal("session", Assert.Single(request.Headers.GetValues("Mcp-Session-Id")));
                Assert.Equal("2025-11-25", Assert.Single(request.Headers.GetValues("MCP-Protocol-Version")));
            }
            if (request.Method == HttpMethod.Delete)
            {
                Methods.Add("DELETE");
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            Assert.Equal(HttpMethod.Post, request.Method);
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken));
            var method = body.GetProperty("method").GetString()!;
            Methods.Add(method);
            if (method == "notifications/initialized")
                return new HttpResponseMessage(HttpStatusCode.Accepted);

            var id = body.GetProperty("id").GetInt32();
            if (method == "initialize")
            {
                var reply = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id,
                        result = new { protocolVersion = Protocol } }), Encoding.UTF8, "application/json"),
                };
                reply.Headers.Add("Mcp-Session-Id", "session");
                return reply;
            }

            if (method == "tools/list")
            {
                var tools = Names.Select(name => new { name, inputSchema = new { type = "object" } });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id,
                        result = new { tools } }), Encoding.UTF8, "application/json"),
                };
            }
            Assert.Equal("tools/call", method);
            var call = body.GetProperty("params");
            if (call.GetProperty("name").GetString() != "describe_entities")
            {
                Assert.Equal("read_records", call.GetProperty("name").GetString());
                var args = call.GetProperty("arguments");
                Assert.Equal(4, args.GetPropertyCount());
                Assert.Equal("Items", args.GetProperty("entity").GetString());
                Assert.Equal("Id,Name", args.GetProperty("select").GetString());
                Assert.Equal("Id gt 0", args.GetProperty("filter").GetString());
                Assert.Equal(35, args.GetProperty("first").GetInt32());
            }
            var message = JsonSerializer.Serialize(new { jsonrpc = "2.0", id,
                result = new { isError = ToolError, content = new[] { new { type = "text", text = Data } } } });
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent($"data: {message}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        }
    }
}
