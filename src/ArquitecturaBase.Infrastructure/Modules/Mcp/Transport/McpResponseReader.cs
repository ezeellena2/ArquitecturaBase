using System.Text.Json;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;

internal static class McpResponseReader
{
    internal const int MaximumBytes = 256 * 1024;

    internal static async Task<JsonElement> ReadAsync(HttpContent content, int requestId, CancellationToken cancellationToken,
        McpResponseBudget? budget = null)
    {
        budget ??= new McpResponseBudget();
        var contentLength = content.Headers.ContentLength;
        if (contentLength > budget.Remaining)
        {
            throw new InvalidDataException("The MCP response exceeded its size limit.");
        }

        await using var contentStream = await content.ReadAsStreamAsync(cancellationToken);
        return content.Headers.ContentType?.MediaType?.ToLowerInvariant() switch
        {
            "application/json" => await ReadJsonAsync(contentStream, contentLength, requestId, budget, cancellationToken),
            "text/event-stream" => await ReadEventStreamAsync(contentStream, requestId, budget, cancellationToken),
            _ => throw new InvalidDataException("The MCP response content type is unsupported."),
        };
    }

    private static async Task<JsonElement> ReadJsonAsync(Stream stream, long? contentLength, int requestId,
        McpResponseBudget budget, CancellationToken cancellationToken)
    {
        using var body = new MemoryStream();
        var chunk = new byte[4096];
        while (budget.Remaining > 0 && (contentLength is null || body.Length < contentLength))
        {
            var length = await budget.ReadAsync(stream, chunk, cancellationToken);
            if (length == 0)
            {
                if (contentLength.HasValue && contentLength != body.Length)
                {
                    throw new InvalidDataException("The MCP response ended before its declared length.");
                }

                return ReadMessage(body.ToArray(), requestId) ?? throw new InvalidDataException("The MCP response did not contain a result.");
            }

            body.Write(chunk, 0, length);
        }

        if (contentLength is null)
        {
            throw new InvalidDataException("The MCP response reached its size limit before ending.");
        }

        return ReadMessage(body.ToArray(), requestId) ?? throw new InvalidDataException("The MCP response did not contain a result.");
    }

    private static async Task<JsonElement> ReadEventStreamAsync(Stream stream, int requestId, McpResponseBudget budget,
        CancellationToken cancellationToken)
    {
        using var line = new MemoryStream();
        using var data = new MemoryStream();
        var chunk = new byte[4096];
        var skipLineFeed = false;
        while (budget.Remaining > 0)
        {
            var length = await budget.ReadAsync(stream, chunk, cancellationToken);
            if (length == 0)
            {
                break;
            }

            for (var index = 0; index < length; index++)
            {
                var current = chunk[index];
                if (current == '\n' && skipLineFeed)
                {
                    skipLineFeed = false;
                    continue;
                }

                skipLineFeed = current == '\r';
                if (current != (byte)'\r' && current != (byte)'\n')
                {
                    line.WriteByte(current);
                    continue;
                }

                if (ProcessLine(line, data, requestId) is { } result)
                {
                    return result;
                }

                line.SetLength(0);
            }
        }

        throw new InvalidDataException("The MCP event stream ended before its result.");
    }

    private static JsonElement? ProcessLine(MemoryStream line, MemoryStream data, int requestId)
    {
        var bytes = line.GetBuffer().AsSpan(0, (int)line.Length);
        if (bytes.Length > 0 && bytes[^1] == '\r')
        {
            bytes = bytes[..^1];
        }

        if (bytes.Length == 0)
        {
            if (data.Length == 0)
            {
                return null;
            }

            var result = ReadMessage(data.ToArray(), requestId);
            data.SetLength(0);
            return result;
        }

        if (bytes.StartsWith("data:"u8))
        {
            bytes = bytes[5..];
            if (bytes.Length > 0 && bytes[0] == ' ')
            {
                bytes = bytes[1..];
            }

            if (data.Length != 0)
            {
                data.WriteByte((byte)'\n');
            }

            data.Write(bytes);
        }

        return null;
    }

    private static JsonElement? ReadMessage(ReadOnlyMemory<byte> bytes, int requestId)
    {
        using var body = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 18 });
        var message = body.RootElement;
        if (message.ValueKind != JsonValueKind.Object ||
            message.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != message.GetPropertyCount() ||
            !message.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != "2.0")
        {
            throw new InvalidDataException("The MCP JSON-RPC envelope is invalid.");
        }

        if (!message.TryGetProperty("id", out var id) && message.TryGetProperty("method", out var notification) &&
            notification.ValueKind == JsonValueKind.String)
        {
            // Notifications convey no authority or arguments and do not trigger any client action.
            return null;
        }

        if (id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var number) || number != requestId ||
            !message.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object || message.TryGetProperty("error", out _))
        {
            throw new InvalidDataException("The MCP response did not match the request.");
        }

        return result.Clone();
    }

    internal sealed class McpResponseBudget(int maximumBytes = MaximumBytes)
    {
        public int Remaining { get; private set; } = maximumBytes;

        public async ValueTask<int> ReadAsync(Stream stream, Memory<byte> chunk, CancellationToken cancellationToken)
        {
            var length = await stream.ReadAsync(chunk[..Math.Min(chunk.Length, Remaining)], cancellationToken);
            Remaining -= length;
            return length;
        }
    }
}
