using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Security;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;

internal sealed class StreamableHttpMcpClient(IHttpClientFactory http, McpKeyRing keys, IOptions<McpSettings> options, TimeProvider clock)
    : IMcpClient
{
    private const string ProtocolVersion = "2025-11-25";

    public async Task<Result<IMcpSession>> OpenAsync(McpRemoteConnectionRow connection, CancellationToken cancellationToken)
    {
        if (!McpConnection.TryHttpsEndpoint(connection.Url, out var endpoint) || endpoint is null || endpoint.Port <= 0 ||
            (IPAddress.TryParse(endpoint.IdnHost, out var address) && !McpAddressPolicy.IsPublic(address)))
        {
            return McpErrors.DestinationNotAllowed;
        }

        var secret = connection.AuthMode == McpAuthMode.None ? null : keys.Reveal(connection.Id, connection.ProtectedSecret);
        if (connection.AuthMode != McpAuthMode.None && string.IsNullOrEmpty(secret))
        {
            return McpErrors.CredentialUnavailable;
        }

        var session = new Session(http, options.Value.TimeoutSeconds, clock, connection.AuthMode, connection.HeaderName, secret, endpoint);
        var result = await session.InitializeAsync(cancellationToken);
        return result.IsFailure ? result.Error : Result.Success<IMcpSession>(session);
    }

    internal sealed class Session(IHttpClientFactory http, int timeoutSeconds, TimeProvider clock,
        McpAuthMode authMode, string? headerName, string? secret, Uri endpoint,
        string clientName = McpInfrastructureRegistration.ClientName) : IMcpSession
    {
        private string? protocol;
        private string? sessionId;
        private int requestId;

        internal async Task<Result> InitializeAsync(CancellationToken cancellationToken)
        {
            var initialized = await SendAsync("initialize", new
            {
                protocolVersion = ProtocolVersion,
                capabilities = new { },
                clientInfo = new { name = "ArquitecturaBase", version = "1" },
            }, isInitialization: true, isNotification: false, cancellationToken);

            if (initialized.IsFailure)
            {
                return initialized.Error;
            }

            var negotiated = StringProperty(initialized.Value, "protocolVersion");
            if (negotiated is not (ProtocolVersion or "2025-06-18" or "2025-03-26"))
            {
                return McpErrors.ResponseInvalid;
            }
            protocol = negotiated;

            return await SendAsync("notifications/initialized", null, isInitialization: false, isNotification: true, cancellationToken);
        }

        public async Task<Result<IReadOnlyList<McpDiscoveredTool>>> ListToolsAsync(CancellationToken cancellationToken)
        {
            var tools = new Dictionary<string, McpDiscoveredTool>(StringComparer.Ordinal);
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            var budget = new McpResponseReader.McpResponseBudget();
            string? cursor = null;
            do
            {
                var response = await SendAsync("tools/list", cursor is null ? null : new { cursor },
                    isInitialization: false, isNotification: false, cancellationToken, budget);
                if (response.IsFailure)
                {
                    return response.Error;
                }

                var page = response.Value;
                if (!page.TryGetProperty("tools", out var listed) || listed.ValueKind != JsonValueKind.Array ||
                    tools.Count + listed.GetArrayLength() > McpSettings.MaximumDiscoveredTools)
                {
                    return McpErrors.ResponseInvalid;
                }

                foreach (var item in listed.EnumerateArray())
                {
                    if (ReadTool(item) is not { } tool || ExposesCredential(tool) || !tools.TryAdd(tool.Name, tool))
                    {
                        return McpErrors.ResponseInvalid;
                    }
                }

                cursor = StringProperty(page, "nextCursor");
                if (page.TryGetProperty("nextCursor", out var cursorValue) && cursorValue.ValueKind != JsonValueKind.String ||
                    cursor is not null && (cursor.Length is < 1 or > 512 || !cursors.Add(cursor) || cursors.Count > 7))
                {
                    return McpErrors.ResponseInvalid;
                }
            }
            while (cursor is not null);

            return Result.Success<IReadOnlyList<McpDiscoveredTool>>([.. tools.Values.OrderBy(tool => tool.Name, StringComparer.Ordinal)]);
        }

        public async Task<Result<string>> ReadToolAsync(string toolName, string argumentsJson, CancellationToken cancellationToken)
        {
            using var arguments = JsonDocument.Parse(argumentsJson);
            var response = await CallAsync(toolName, arguments.RootElement, cancellationToken);
            if (response.IsFailure)
            {
                return response.Error;
            }

            var result = response.Value;
            if (result.TryGetProperty("isError", out var isError) && isError.ValueKind != JsonValueKind.False)
            {
                return McpErrors.Unavailable;
            }

            if (result.TryGetProperty("structuredContent", out var structured) && structured.ValueKind == JsonValueKind.Object)
            {
                if (secret is not null && ContainsSecret(structured, secret))
                {
                    return McpErrors.ResponseInvalid;
                }

                return SafeText(structured.GetRawText(), 3000) ?? "";
            }

            if (!result.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                return McpErrors.ResponseInvalid;
            }

            var text = new StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (StringProperty(item, "type") != "text" || StringProperty(item, "text") is not { } value)
                {
                    continue;
                }

                var cleaned = SafeText(value, 3000 - text.Length);
                if (IsSecret(value) || IsSecret(cleaned))
                {
                    return McpErrors.ResponseInvalid;
                }

                if (cleaned is null)
                {
                    continue;
                }

                if (text.Length != 0 && text.Length < 3000)
                {
                    text.Append('\n');
                }

                text.Append(cleaned.AsSpan(0, Math.Min(cleaned.Length, 3000 - text.Length)));
                if (text.Length >= 3000)
                {
                    break;
                }
            }

            return text.Length == 0 ? McpErrors.ResponseInvalid : text.ToString();
        }

        internal Task<Result<JsonElement>> ListNativeToolsAsync(CancellationToken cancellationToken) =>
            SendAsync("tools/list", new { }, isInitialization: false, isNotification: false, cancellationToken);

        internal Task<Result<JsonElement>> CallAsync(string name, object arguments, CancellationToken cancellationToken,
            McpResponseReader.McpResponseBudget? budget = null) =>
            SendAsync("tools/call", new { name, arguments }, isInitialization: false, isNotification: false, cancellationToken, budget);

        internal async ValueTask CloseAsync()
        {
            if (sessionId is null || protocol is null)
                return;

            using var request = new HttpRequestMessage(HttpMethod.Delete, endpoint);
            request.Headers.Add("Mcp-Session-Id", sessionId);
            request.Headers.Add("MCP-Protocol-Version", protocol);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1), clock);
            using var client = http.CreateClient(clientName);
            try
            {
                using var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                // Streamable HTTP session termination is best effort and must never replay the read.
            }
        }

        private static McpDiscoveredTool? ReadTool(JsonElement item)
        {
            var name = StringProperty(item, "name");
            if (name is null || !McpToolSchema.Identifier(name) ||
                item.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != item.GetPropertyCount())
            {
                return null;
            }

            var schema = item.TryGetProperty("inputSchema", out var input) ? McpToolSchema.Parse(input) : null;
            var annotationsInvalid = item.TryGetProperty("annotations", out var annotations) &&
                (annotations.ValueKind != JsonValueKind.Object ||
                 annotations.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() != annotations.GetPropertyCount() ||
                 InvalidHint(annotations, "readOnlyHint") ||
                 InvalidHint(annotations, "destructiveHint"));
            var writes = annotations.ValueKind == JsonValueKind.Object &&
                ((annotations.TryGetProperty("readOnlyHint", out var readOnly) && readOnly.ValueKind == JsonValueKind.False) ||
                (annotations.TryGetProperty("destructiveHint", out var destructive) && destructive.ValueKind == JsonValueKind.True));
            var compatibility = writes ? McpCompatibility.WritesData
                : schema is null || annotationsInvalid ? McpCompatibility.NonScalarSchema : McpCompatibility.Compatible;
            return new McpDiscoveredTool(name, SafeText(StringProperty(item, "title"), 120),
                SafeText(StringProperty(item, "description"), 2000), compatibility, schema);
        }

        private async Task<Result<JsonElement>> SendAsync(string method, object? parameters, bool isInitialization, bool isNotification,
            CancellationToken cancellationToken, McpResponseReader.McpResponseBudget? budget = null)
        {
            var call = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["method"] = method };
            var id = Interlocked.Increment(ref requestId);
            if (!isNotification)
            {
                call["id"] = id;
            }

            if (parameters is not null)
            {
                call["params"] = parameters;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(call)),
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            if (sessionId is not null)
            {
                request.Headers.Add("Mcp-Session-Id", sessionId);
            }

            if (protocol is not null)
            {
                request.Headers.Add("MCP-Protocol-Version", protocol);
            }

            if (authMode == McpAuthMode.Bearer)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            }
            else if (authMode == McpAuthMode.CustomHeader &&
                (headerName is null || !request.Headers.TryAddWithoutValidation(headerName, secret)))
            {
                return McpErrors.CredentialUnavailable;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            using var client = http.CreateClient(clientName);
            try
            {
                using var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
                if ((int)reply.StatusCode is >= 300 and < 400)
                {
                    return McpErrors.DestinationNotAllowed;
                }

                if (!reply.IsSuccessStatusCode)
                {
                    return McpErrors.Unavailable;
                }

                if (reply.Headers.TryGetValues("Mcp-Session-Id", out var sessionHeaders))
                {
                    var values = sessionHeaders.ToArray();
                    if (values is not [var token] || token.Length is < 1 or > 256 ||
                        token.Any(character => character is < '!' or > '~' || character == ',') ||
                        (!isInitialization && sessionId != token))
                    {
                        return McpErrors.ResponseInvalid;
                    }

                    sessionId = token;
                }

                if (isNotification)
                {
                    return reply.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent
                        ? Result.Success(default(JsonElement)) : McpErrors.ResponseInvalid;
                }

                return await McpResponseReader.ReadAsync(reply.Content, id, linked.Token, budget);
            }
            catch (HttpRequestException exception) when (exception.InnerException is McpBlockedDestinationException)
            {
                return McpErrors.DestinationNotAllowed;
            }
            catch (InvalidDataException)
            {
                return McpErrors.ResponseInvalid;
            }
            catch (JsonException)
            {
                return McpErrors.ResponseInvalid;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException)
            {
                return McpErrors.Unavailable;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                return McpErrors.Timeout;
            }
        }

        private bool ExposesCredential(McpDiscoveredTool tool) =>
            IsSecret(tool.Name) || IsSecret(tool.Title) || IsSecret(tool.Description) ||
            tool.Schema?.Parameters.Any(ExposesCredential) == true;

        private bool ExposesCredential(McpParameter parameter) =>
            IsSecret(parameter.Name) || parameter.Options.Any(IsSecret) ||
            parameter.Properties?.Any(ExposesCredential) == true ||
            (parameter.Items is not null && ExposesCredential(parameter.Items));

        private static bool ContainsSecret(JsonElement element, string secret) => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString()!.Contains(secret, StringComparison.Ordinal),
            JsonValueKind.Object => element.EnumerateObject().Any(property =>
                property.Name.Contains(secret, StringComparison.Ordinal) || ContainsSecret(property.Value, secret)),
            JsonValueKind.Array => element.EnumerateArray().Any(value => ContainsSecret(value, secret)),
            _ => false,
        };

        private bool IsSecret(string? text) => secret is not null && text?.Contains(secret, StringComparison.Ordinal) == true;

        private static string? StringProperty(JsonElement element, string property) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;

        private static bool InvalidHint(JsonElement annotations, string field) =>
            annotations.TryGetProperty(field, out var value) && value.ValueKind is not (JsonValueKind.True or JsonValueKind.False);

        private static string? SafeText(string? value, int maximum)
        {
            if (string.IsNullOrWhiteSpace(value) || maximum <= 0)
            {
                return null;
            }

            var result = new StringBuilder(Math.Min(value.Length, maximum));
            foreach (var symbol in value.EnumerateRunes())
            {
                if (Rune.GetUnicodeCategory(symbol) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format)
                {
                    if (symbol.Value is '\n' or '\t' && result.Length < maximum)
                    {
                        result.Append(' ');
                    }

                    continue;
                }

                if (result.Length + symbol.Utf16SequenceLength > maximum)
                {
                    break;
                }

                result.Append(symbol.ToString());
            }

            return result.ToString().Trim();
        }
    }
}
