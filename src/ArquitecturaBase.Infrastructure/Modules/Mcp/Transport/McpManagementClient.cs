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
        public async Task<string?> ReadAsync(McpManagementRead read, CancellationToken cancellationToken)
        {
            var reply = await session.CallAsync("read_records", new
            {
                entity = read.Entity,
                select = string.Join(',', read.Columns),
                first = McpManagementRead.RowLimit,
            }, cancellationToken);
            return reply.IsSuccess ? Project(reply.Value, read) : null;
        }

        public ValueTask DisposeAsync() => session.CloseAsync();
    }

    // DAB 2.1.7 wraps a JSON page in one text block. Never expose the SQL message, session, or continuation token.
    private static string? Project(JsonElement reply, McpManagementRead read)
    {
        if (!UniqueObject(reply) || reply.TryGetProperty("isError", out var error) && error.ValueKind != JsonValueKind.False ||
            !reply.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array || content.GetArrayLength() != 1 ||
            !UniqueObject(content[0]) || !HasText(content[0], "type", "text") ||
            !content[0].TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            return null;

        try
        {
            using var data = JsonDocument.Parse(text.GetString()!, new JsonDocumentOptions { MaxDepth = 6, AllowDuplicateProperties = false });
            var payload = data.RootElement;
            if (payload.ValueKind != JsonValueKind.Object || !HasText(payload, "status", "success") || !HasText(payload, "entity", read.Entity) ||
                !payload.TryGetProperty("result", out var page) || page.ValueKind != JsonValueKind.Object ||
                !page.TryGetProperty("value", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > McpManagementRead.RowLimit)
                return null;

            var hasMore = page.TryGetProperty("after", out var cursor);
            if (page.GetPropertyCount() != (hasMore ? 2 : 1) || hasMore && (cursor.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(cursor.GetString())))
                return null;

            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || row.GetPropertyCount() != read.Columns.Length ||
                    read.Columns.Any(column => !row.TryGetProperty(column, out var value) || value.ValueKind is JsonValueKind.Array or JsonValueKind.Object))
                    return null;
            }

            return JsonSerializer.Serialize(new { rows, hasMore });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool UniqueObject(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == value.GetPropertyCount();

    private static bool HasText(JsonElement value, string field, string expected) =>
        value.TryGetProperty(field, out var found) && found.ValueKind == JsonValueKind.String && found.ValueEquals(expected);
}
