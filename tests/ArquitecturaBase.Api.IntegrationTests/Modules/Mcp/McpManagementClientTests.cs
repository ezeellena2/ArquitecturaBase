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
    private static readonly McpManagementRead Projection = new()
    {
        Name = "items", Entity = "Items", Columns = ["Id", "Name"], Permission = "users.read",
    };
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
    public async Task An_empty_last_page_is_a_successful_read()
    {
        using var server = new Server { Data = """{"status":"success","entity":"Items","result":{"value":[]}}""" };
        Assert.Equal("""{"rows":[],"hasMore":false}""", await ReadAsync(server));
    }

    [Fact]
    public async Task Only_one_bounded_projection_goes_to_the_local_server_and_no_cursor_or_messages_return()
    {
        using var server = new Server();
        var result = await ReadAsync(server);
        Assert.Equal("""{"rows":[{"Id":1,"Name":"One"}],"hasMore":true}""", result);
        Assert.Equal(["initialize", "notifications/initialized", "tools/call", "DELETE"], server.Methods);
    }

    [Theory]
    [InlineData("""{"status":"error","message":"private"}""")]
    [InlineData("""{"status":"success","entity":"Other","result":{"value":[]}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[{"Id":1,"Name":"a","Private":1}]}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[{"Id":1,"Name":{"Private":1}}]}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[{"Id":1,"Id":2}]}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[{"Id":1}]}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[],"after":false}}""")]
    [InlineData("""{"status":"success","entity":"Items","result":{"value":[],"nextLink":"internal"}}""")]
    [InlineData("private")]
    public async Task The_client_withholds_errors_incomplete_or_unapproved_data(string body)
    {
        using var server = new Server { Data = body };
        Assert.Null(await ReadAsync(server));
        Assert.Single(server.Methods, method => method == "tools/call");
    }

    [Fact]
    public async Task An_overlong_page_is_never_truncated_or_replayed()
    {
        using var server = new Server
        {
            Data = JsonSerializer.Serialize(new { status = "success", entity = "Items",
                result = new { value = Enumerable.Repeat(new { Id = 1, Name = "One" }, 11) } }),
        };
        Assert.Null(await ReadAsync(server));
        Assert.Single(server.Methods, method => method == "tools/call");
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
        return await session.ReadAsync(Projection, Token);
    }

    private sealed class Server : HttpMessageHandler, IHttpClientFactory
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
            if (Methods.Count > 0)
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

            Assert.Equal("tools/call", method);
            var call = body.GetProperty("params");
            Assert.Equal("read_records", call.GetProperty("name").GetString());
            var args = call.GetProperty("arguments");
            Assert.Equal(3, args.GetPropertyCount());
            Assert.Equal("Items", args.GetProperty("entity").GetString());
            Assert.Equal("Id,Name", args.GetProperty("select").GetString());
            Assert.Equal(10, args.GetProperty("first").GetInt32());
            var message = JsonSerializer.Serialize(new { jsonrpc = "2.0", id,
                result = new { isError = ToolError, content = new[] { new { type = "text", text = Data } } } });
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent($"data: {message}\n\n", Encoding.UTF8, "text/event-stream"),
            };
        }
    }
}
