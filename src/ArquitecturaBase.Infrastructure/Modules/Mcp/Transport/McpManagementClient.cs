using System.Net;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;

internal sealed class McpManagementClient(IHttpClientFactory http, IOptions<McpSettings> options, TimeProvider clock)
    : IMcpManagementClient
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:8090/mcp");
    // DAB can return the whole schema in one unpaged event.
    private const int CatalogBytes = 1024 * 1024;

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ActivityHeadersPropagator = null,
        ConnectCallback = static (context, token) =>
        {
            if (context.DnsEndPoint.Host != Endpoint.Host || context.DnsEndPoint.Port != Endpoint.Port)
                throw new HttpRequestException("Unexpected management endpoint.");

            return McpAddressPolicy.ConnectSocketAsync(new IPEndPoint(IPAddress.Loopback, Endpoint.Port), token);
        },
        MaxResponseHeadersLength = 32,
        MaxResponseDrainSize = 0,
    };

    public async Task<IMcpManagementSession?> OpenAsync(CancellationToken cancellationToken)
    {
        var session = new StreamableHttpMcpClient.Session(http, options.Value.TimeoutSeconds, clock,
            McpAuthMode.None, null, null, Endpoint, McpInfrastructureRegistration.ManagementClientName);
        try
        {
            var initialized = await session.InitializeAsync(cancellationToken);
            if (initialized.IsSuccess)
                return new ManagementSession(session);
        }
        catch
        {
            await session.CloseAsync();
            throw;
        }

        await session.CloseAsync();
        return null;
    }

    private sealed class ManagementSession(StreamableHttpMcpClient.Session session) : IMcpManagementSession
    {
        public async Task<JsonElement?> ListAsync(CancellationToken cancellationToken)
        {
            var response = await session.ListNativeToolsAsync(cancellationToken);
            if (response.IsFailure || response.Value.ValueKind != JsonValueKind.Object ||
                !response.Value.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array)
                return null;

            var reads = tools.EnumerateArray().Where(tool =>
                tool.ValueKind == JsonValueKind.Object && tool.TryGetProperty("name", out var name) &&
                name.ValueKind == JsonValueKind.String && McpPublishedSettings.IsManagementRead(name.GetString())).ToArray();
            return JsonSerializer.SerializeToElement(new { tools = reads });
        }

        public async Task<JsonElement?> CallAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
        {
            if (!McpPublishedSettings.IsManagementRead(name) || arguments.ValueKind != JsonValueKind.Object) return null;
            var budget = name == "describe_entities" ? new McpResponseReader.McpResponseBudget(CatalogBytes) : null;
            var reply = await session.CallAsync(name, arguments, cancellationToken, budget);
            if (reply.IsFailure || reply.Value.ValueKind != JsonValueKind.Object ||
                reply.Value.TryGetProperty("isError", out var error) && error.ValueKind != JsonValueKind.False ||
                !reply.Value.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                return null;
            return reply.Value;
        }

        public ValueTask DisposeAsync() => session.CloseAsync();
    }
}
