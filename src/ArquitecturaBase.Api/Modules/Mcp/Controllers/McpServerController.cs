using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Api.Authentication;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ArquitecturaBase.Api.Modules.Mcp.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[OwnProtocol]
[AllowAnonymous]
public sealed class McpServerController(IEnumerable<DelegatedClient> clients, IMcpPublishedReadService reads) : ControllerBase
{
    private const string MetadataPath = "/.well-known/oauth-protected-resource";
    private static readonly string[] BearerMethods = ["header"];

    [HttpGet(".well-known/oauth-protected-resource/mcp/{resource}")]
    public IActionResult Metadata(string resource)
    {
        var client = Find(resource);
        if (client is null) return NotFound();
        return Ok(new
        {
            resource = client.Audience.AbsoluteUri,
            authorization_servers = new[] { client.Audience.GetLeftPart(UriPartial.Authority) + "/" },
            scopes_supported = new[] { client.Scope, Scopes.OfflineAccess },
            bearer_methods_supported = BearerMethods,
        });
    }

    [HttpPost("mcp/{resource}")]
    [DelegatedResource]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Invoke(string resource, CancellationToken cancellationToken)
    {
        var client = Find(resource);
        if (client is null) return NotFound();
        Response.Headers.CacheControl = "no-store";
        var origin = client.Audience.GetLeftPart(UriPartial.Authority);
        if (Request.Headers.ContainsKey("X-MS-API-ROLE") ||
            Request.Headers.ContainsKey("Origin") && Request.Headers.Origin.ToString() != origin)
            return StatusCode(StatusCodes.Status403Forbidden);

        if (Request.Query.ContainsKey("access_token") || Request.Headers.Authorization.Count != 1 ||
            !Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            User.Identity?.IsAuthenticated != true || !User.HasPresenter(client.ClientId) ||
            !User.HasAudience(client.Audience.AbsoluteUri) || !User.HasScope(client.Scope) ||
            !Guid.TryParse(User.GetClaim(Claims.Subject), CultureInfo.InvariantCulture, out var userId))
        {
            Response.Headers.WWWAuthenticate =
                $"Bearer resource_metadata=\"{origin}{MetadataPath}{client.Audience.AbsolutePath}\", scope=\"{client.Scope} offline_access\"";
            return Unauthorized();
        }
        if (!await reads.CanAccessAsync(userId, resource, cancellationToken))
            return StatusCode(StatusCodes.Status403Forbidden);
        if (!Request.HasJsonContentType()) return StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (Request.Headers.TryGetValue("MCP-Protocol-Version", out var version) && !Supported(version.ToString()))
            return BadRequest();

        JsonElement body;
        try
        {
            body = await Request.ReadFromJsonAsync<JsonElement>(cancellationToken);
        }
        catch (JsonException)
        {
            return Failure(null, -32700, "Parse error");
        }
        if (Text(body, "jsonrpc") != "2.0" || Text(body, "method") is not { } method)
            return Failure(null, -32600, "Invalid Request");
        if (!body.TryGetProperty("id", out var id))
            return method.StartsWith("notifications/", StringComparison.Ordinal) ?
                Accepted() : Failure(null, -32600, "Invalid Request");
        if (id.ValueKind != JsonValueKind.String && (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out _)))
            return Failure(null, -32600, "Invalid Request");

        body.TryGetProperty("params", out var parameters);
        switch (method)
        {
            case "initialize":
                var requested = Text(parameters, "protocolVersion");
                return Success(id, new
                {
                    protocolVersion = Supported(requested) ? requested : "2025-11-25",
                    capabilities = new { tools = new { listChanged = false } },
                    serverInfo = new { name = resource, version = "1.0.0" },
                });
            case "ping":
                return Success(id, new { });
            case "tools/list":
                var tools = await reads.ListAsync(userId, resource, cancellationToken);
                if (!await HttpContext.IsCurrentAsync(cancellationToken)) return Unauthorized();
                if (tools.Count == 0) return StatusCode(StatusCodes.Status403Forbidden);
                return Success(id, new
                {
                    tools = tools.Select(t => new
                    {
                        name = t.Name, description = t.Description,
                        inputSchema = new { type = "object", properties = new { }, additionalProperties = false },
                        annotations = new { readOnlyHint = true, destructiveHint = false },
                    }),
                });
            case "tools/call":
                if (Text(parameters, "name") is not { } name) return Failure(id, -32602, "Invalid params");
                if (!parameters.TryGetProperty("arguments", out var arguments))
                    arguments = JsonSerializer.SerializeToElement(new { });
                if (arguments.ValueKind != JsonValueKind.Object || arguments.GetPropertyCount() != 0)
                    return Failure(id, -32602, "Invalid params");
                var text = await reads.CallAsync(userId, resource, name, arguments, cancellationToken);
                if (!await HttpContext.IsCurrentAsync(cancellationToken)) return Unauthorized();
                if (!await reads.CanAccessAsync(userId, resource, cancellationToken))
                    return StatusCode(StatusCodes.Status403Forbidden);
                return text is null ? Failure(id, -32602, "Tool unavailable") :
                    Success(id, new { content = new[] { new { type = "text", text } }, isError = false });
            default:
                return Failure(id, -32601, "Method not found");
        }
    }

    private DelegatedClient? Find(string resource) => clients.SingleOrDefault(c => c.Resource == resource);

    private static bool Supported(string? version) => version is "2025-03-26" or "2025-06-18" or "2025-11-25";

    private static string? Text(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString() : null;

    private OkObjectResult Success(JsonElement id, object result) => Ok(new { jsonrpc = "2.0", id, result });

    private OkObjectResult Failure(JsonElement? id, int code, string message) =>
        Ok(new { jsonrpc = "2.0", id, error = new { code, message } });
}
